using System.Collections.Immutable;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using Opc.Ua;
using Opc.Ua.Client;
using ISession = Opc.Ua.Client.ISession;
using Vigil.Core;
using Vigil.Host.Persistence;

namespace Vigil.Host.Integration;

public sealed class InterlockClient(Contract contract, Historian historian, ILogger<InterlockClient> logger,
    IConfiguration configuration, VigilStore store) : BackgroundService
{
    private readonly object gate = new();
    private static readonly ITelemetryContext UaTelemetry = DefaultTelemetry.Create(_ => { });
    private readonly Dictionary<string, long> advances = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim commandGate = new(1, 1);
    private readonly string endpointUrl = RequireLocal(configuration["Vigil:OpcEndpoint"] ?? Contract.LoopbackEndpoint);
    private LinkSnapshot snapshot = new(LinkState.Waiting, null, DateTimeOffset.UtcNow, null, null, 0, 0,
        null, ImmutableDictionary<string, Observation>.Empty);
    private (ISession Session, ushort Namespace)? active;
    private long lastObservation = Stopwatch.GetTimestamp();

    public static string RequireLocal(string url) => url == Contract.LoopbackEndpoint
        ? url : throw new InvalidOperationException("Only the pinned numeric loopback OPC UA endpoint is allowed.");

    public LinkSnapshot Snapshot { get { lock (gate) return snapshot; } }
    public IReadOnlyDictionary<string, string> Freshness
    {
        get
        {
            lock (gate)
            {
                var freshnessWindow = Math.Max(2000, 5 * snapshot.PublishingMs.GetValueOrDefault());
                return snapshot.Signals.ToDictionary(entry => entry.Key, entry =>
                    snapshot.State != LinkState.Online ? "cached" :
                    entry.Value.SourceTime is null ? "source-time-unknown" :
                    advances.TryGetValue(entry.Key, out var last) && Stopwatch.GetElapsedTime(last).TotalMilliseconds > freshnessWindow
                        ? "source-time-frozen" : "recent");
            }
        }
    }

    public double ObservationSilenceMs => Stopwatch.GetElapsedTime(Interlocked.Read(ref lastObservation)).TotalMilliseconds;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var config = await CreateConfiguration(stoppingToken);
        var attempt = 0;
        var failureStreak = 0;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                SetState(LinkState.Connecting, null, ++attempt);
                try
                {
                    await ObserveSession(config, () => failureStreak = 0, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception error) when (error is ServiceResultException or IOException or SocketException or
                    TimeoutException or OperationCanceledException or InvalidOperationException)
                {
                    logger.LogWarning("OPC UA session {Attempt} ended: {Message}", attempt, error.Message);
                    SetState(LinkState.Retrying, error.Message, attempt);
                    var delay = TimeSpan.FromSeconds(Math.Min(15, Math.Pow(2, Math.Min(failureStreak++, 4))));
                    await Task.Delay(delay, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally { SetState(LinkState.Stopped, null, attempt); }
    }

    private async Task ObserveSession(ApplicationConfiguration config, Action onConnected, CancellationToken ct)
    {
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        setup.CancelAfter(TimeSpan.FromSeconds(12));
        var setupToken = setup.Token;
        var endpoint = await CoreClientUtils.SelectEndpointAsync(config, endpointUrl, false, 4000, UaTelemetry, setupToken)
            ?? throw new InvalidOperationException("No OPC UA endpoint returned from discovery.");
        endpoint.EndpointUrl = endpointUrl;
        if (endpoint.SecurityPolicyUri != SecurityPolicies.None ||
            endpoint.SecurityMode != MessageSecurityMode.None ||
            !endpoint.UserIdentityTokens.Any(policy => policy.TokenType == UserTokenType.Anonymous))
            throw new InvalidOperationException("The published Interlock anonymous endpoint was not found.");

        var configured = new ConfiguredEndpoint(null, endpoint, EndpointConfiguration.Create(config));
        using var session = await new DefaultSessionFactory(UaTelemetry).CreateAsync(
            config, configured, false, "Vigil workstation", 10000, null, null, setupToken);
        var disconnected = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.KeepAliveInterval = 1000;
        session.KeepAlive += (_, args) =>
        {
            if (args.Status is { } status && ServiceResult.IsBad(status)) disconnected.TrySetResult(status.ToString());
        };
        var sessionId = Guid.NewGuid();
        try
        {
            var nsValue = await session.ReadValueAsync(VariableIds.Server_NamespaceArray, setupToken);
            var index = nsValue.Value is string[] names ? Array.IndexOf(names, contract.NamespaceUri) : -1;
            if (index <= 0) throw new InvalidOperationException("Published Interlock namespace absent.");
            var ns = checked((ushort)index);
            await ValidateNodes(session, ns, setupToken);
            var initial = await ReadInitial(session, ns, setupToken);

            using var subscription = new Subscription(session.DefaultSubscription)
            {
                PublishingInterval = contract.SamplingMs,
                KeepAliveCount = 10,
                LifetimeCount = 90
            };

            lock (gate)
            {
                advances.Clear();
                snapshot = snapshot with
                {
                    Session = sessionId, Signals = ImmutableDictionary<string, Observation>.Empty,
                    ValidatedNodes = contract.Nodes.Length
                };
            }

            for (var i = 0; i < contract.Nodes.Length; i++)
            {
                var signal = contract.Nodes[i];
                Accept(sessionId, signal, initial[i]);
                var item = new MonitoredItem(subscription.DefaultItem)
                {
                    DisplayName = signal.Id,
                    StartNodeId = new NodeId(signal.Id, ns),
                    AttributeId = Attributes.Value,
                    SamplingInterval = contract.SamplingMs,
                    QueueSize = 8,
                    DiscardOldest = true,
                    Filter = new DataChangeFilter { Trigger = DataChangeTrigger.StatusValueTimestamp }
                };
                item.Notification += (sender, _) =>
                {
                    foreach (var value in sender.DequeueValues()) Accept(sessionId, signal, value);
                };
                subscription.AddItem(item);
            }

            session.AddSubscription(subscription);
            await subscription.CreateAsync(setupToken);
            if (!subscription.Created || subscription.MonitoredItems.Any(item =>
                !item.Created || ServiceResult.IsBad(item.Status.Error)))
                throw new InvalidOperationException("One or more contract signals could not be monitored.");

            lock (gate)
            {
                active = (session, ns);
                snapshot = snapshot with
                {
                    State = LinkState.Online, ChangedAt = DateTimeOffset.UtcNow,
                    PublishingMs = subscription.CurrentPublishingInterval,
                    MaxSamplingMs = subscription.MonitoredItems.Max(item => item.Status.SamplingInterval),
                    Detail = null
                };
            }

            logger.LogInformation("Interlock session {Session}: {Nodes} validated nodes at {Interval} ms",
                sessionId, contract.Nodes.Length, subscription.CurrentPublishingInterval);
            RecordSession(sessionId, "Online");
            onConnected();
            var reason = await disconnected.Task.WaitAsync(ct);
            throw new IOException(reason);
        }
        finally
        {
            lock (gate)
            {
                active = null;
                if (snapshot.Session == sessionId)
                    snapshot = snapshot with { State = ct.IsCancellationRequested ? LinkState.Stopped : LinkState.Retrying,
                        ChangedAt = DateTimeOffset.UtcNow };
            }
            RecordSession(sessionId, ct.IsCancellationRequested ? "Stopped" : "Disconnected");
            using var close = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try { await session.CloseAsync(close.Token); }
            catch (Exception error) when (error is ServiceResultException or OperationCanceledException or IOException or SocketException)
            {
                logger.LogDebug(error, "OPC UA session close interrupted");
            }
        }
    }

    private async Task ValidateNodes(ISession session, ushort ns, CancellationToken ct)
    {
        var request = new BrowseDescriptionCollection
        {
            new()
            {
                NodeId = new NodeId(contract.Object, ns), BrowseDirection = BrowseDirection.Forward,
                ReferenceTypeId = ReferenceTypeIds.HasComponent, IncludeSubtypes = true,
                NodeClassMask = (uint)NodeClass.Variable, ResultMask = (uint)BrowseResultMask.All
            }
        };
        var result = (await session.BrowseAsync(null, null, 0, request, ct)).Results.Single();
        if (!StatusCode.IsGood(result.StatusCode) || result.ContinuationPoint is { Length: > 0 } ||
            result.References.Count != contract.Nodes.Length ||
            !contract.Nodes.All(node => result.References.Any(reference =>
                reference.NodeId == new ExpandedNodeId(new NodeId(node.Id, ns)) &&
                reference.BrowseName.Name == node.Id)))
            throw new InvalidOperationException("OPC UA browse contract mismatch.");

        uint[] attributes = [Attributes.DataType, Attributes.ValueRank, Attributes.AccessLevel, Attributes.UserAccessLevel];
        var reads = new ReadValueIdCollection(contract.Nodes.SelectMany(node => attributes.Select(attribute =>
            new ReadValueId { NodeId = new NodeId(node.Id, ns), AttributeId = attribute })));
        var reply = (await session.ReadAsync(null, 0, TimestampsToReturn.Neither, reads, ct)).Results;
        if (reply.Count != reads.Count || reply.Any(item => !StatusCode.IsGood(item.StatusCode)))
            throw new InvalidOperationException("OPC UA contract attributes unavailable.");

        for (var i = 0; i < contract.Nodes.Length; i++)
        {
            var node = contract.Nodes[i];
            var expectedType = new NodeId((uint)Enum.Parse<BuiltInType>(node.Type));
            var expectedAccess = node.Access == "rw" ? AccessLevels.CurrentReadOrWrite : AccessLevels.CurrentRead;
            var offset = i * attributes.Length;
            if (!Equals(reply[offset].Value, expectedType) ||
                !Equals(reply[offset + 1].Value, ValueRanks.Scalar) ||
                reply[offset + 2].Value is not byte access || (access & 3) != expectedAccess ||
                reply[offset + 3].Value is not byte userAccess || (userAccess & 3) != expectedAccess)
                throw new InvalidOperationException($"OPC UA attributes mismatch for {node.Id}.");
        }
    }

    private async Task<DataValueCollection> ReadInitial(ISession session, ushort ns, CancellationToken ct)
    {
        var reads = new ReadValueIdCollection(contract.Nodes.Select(signal =>
            new ReadValueId { NodeId = new NodeId(signal.Id, ns), AttributeId = Attributes.Value }));
        var response = await session.ReadAsync(null, 0, TimestampsToReturn.Both, reads, ct);
        if (response.Results.Count != reads.Count)
            throw new InvalidOperationException("Incomplete initial OPC UA read.");
        for (var i = 0; i < reads.Count; i++)
            if (StatusCode.IsGood(response.Results[i].StatusCode) &&
                !contract.Nodes[i].Matches(response.Results[i].Value))
                throw new InvalidOperationException($"Unexpected initial value type for {contract.Nodes[i].Id}.");
        return response.Results;
    }

    private void Accept(Guid session, Signal signal, DataValue raw)
    {
        var sample = new Observation(session, signal.Id, signal.Type, signal.Unit,
            signal.Matches(raw.Value) ? JsonSerializer.Serialize(raw.Value) : null,
            raw.SourceTimestamp == DateTime.MinValue ? null : new DateTimeOffset(DateTime.SpecifyKind(raw.SourceTimestamp, DateTimeKind.Utc)),
            DateTimeOffset.UtcNow, raw.StatusCode.Code, signal.MeasurementStatus);
        lock (gate)
        {
            if (snapshot.Session != session || snapshot.State is not (LinkState.Connecting or LinkState.Online))
                return;
            if (snapshot.Signals.TryGetValue(signal.Id, out var previous) &&
                sample.SourceTime < previous.SourceTime)
            {
                historian.Offer(sample with { ArrivedOutOfOrder = true });
                return;
            }
            if (sample.SourceTime is not null && sample.SourceTime != previous?.SourceTime)
                advances[signal.Id] = Stopwatch.GetTimestamp();
            snapshot = snapshot with { Signals = snapshot.Signals.SetItem(signal.Id, sample) };
            Interlocked.Exchange(ref lastObservation, Stopwatch.GetTimestamp());
            historian.Offer(sample);
        }
    }

    public async Task<WriteResult> WriteAsync(ParcelWrite request, CancellationToken ct)
    {
        await commandGate.WaitAsync(ct);
        try
        {
            (ISession Session, ushort Namespace)? connection;
            LinkSnapshot latest;
            lock (gate) { connection = active; latest = snapshot; }
            if (connection is not { } target || ObservationSilenceMs > Math.Max(2000, 5 * latest.PublishingMs.GetValueOrDefault()))
                return new(WriteOutcome.Unavailable);
            if (request.Target == "Command" && request.Value is int code &&
                latest.Signals.TryGetValue("AvailableCommands", out var commands) &&
                commands.Status < 0x40000000 && uint.TryParse(commands.Value, out var mask) &&
                (mask & (1u << (code - 1))) == 0)
                return new(WriteOutcome.InvalidState);

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(4));
            var began = Stopwatch.GetTimestamp();
            try
            {
                var response = await target.Session.WriteAsync(null, new WriteValueCollection
                {
                    new() { NodeId = new NodeId(request.Target, target.Namespace), AttributeId = Attributes.Value,
                        Value = new DataValue(new Variant(request.Value)) }
                }, deadline.Token);
                var elapsed = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                if (response.Results.Count != 1) return new(WriteOutcome.Ambiguous, RoundTripMs: elapsed);
                var result = response.Results[0];
                return new(StatusCode.IsGood(result) ? WriteOutcome.Accepted :
                    StatusCode.IsBad(result) ? WriteOutcome.Rejected : WriteOutcome.Ambiguous, result.Code, elapsed);
            }
            catch (Exception error) when (error is ServiceResultException or OperationCanceledException or
                ObjectDisposedException or IOException or SocketException or TimeoutException)
            {
                logger.LogWarning("OPC UA Write did not return a definitive result: {Message}", error.Message);
                return new(WriteOutcome.Ambiguous, RoundTripMs: Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            }
        }
        finally { commandGate.Release(); }
    }

    private void RecordSession(Guid sessionId, string outcome)
    {
        try { store.RecordAudit("OPC UA", "opcua.session", sessionId.ToString("D"), outcome, sessionId.ToString("D")); }
        catch (Microsoft.Data.Sqlite.SqliteException error)
        {
            logger.LogWarning(error, "Could not persist OPC UA session transition {State}", outcome);
        }
    }

    private void SetState(LinkState state, string? detail, int attempts)
    {
        lock (gate)
            snapshot = snapshot with { State = state, ChangedAt = DateTimeOffset.UtcNow, Attempts = attempts,
                Detail = detail, PublishingMs = null, MaxSamplingMs = null, ValidatedNodes = 0 };
    }

    private static async Task<ApplicationConfiguration> CreateConfiguration(CancellationToken ct)
    {
        var store = Path.Combine(Path.GetTempPath(), "vigil-opcua");
        CertificateTrustList Trust(string name) => new() { StoreType = "Directory", StorePath = Path.Combine(store, name) };
        var config = new ApplicationConfiguration
        {
            ApplicationName = "Vigil",
            ApplicationType = ApplicationType.Client,
            ApplicationUri = "urn:localhost:vigil:workstation",
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier { StoreType = "Directory", StorePath = Path.Combine(store, "app") },
                TrustedPeerCertificates = Trust("trusted"),
                TrustedIssuerCertificates = Trust("issuers"),
                RejectedCertificateStore = Trust("rejected"),
                AutoAcceptUntrustedCertificates = false
            },
            TransportConfigurations = new TransportConfigurationCollection(),
            TransportQuotas = new TransportQuotas { OperationTimeout = 4000 },
            ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = 10000 }
        };
        await config.ValidateAsync(ApplicationType.Client, ct);
        return config;
    }
}
