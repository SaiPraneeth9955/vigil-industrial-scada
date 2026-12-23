# Validation and troubleshooting

## Reproduction

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet test -c Release --no-build --no-restore
```

Enable the wire gate with `VIGIL_WIRE_TEST=1`. On Windows with the verified binary, set `VIGIL_WIRE_DAEMON_WSL=Ubuntu-24.04` and `VIGIL_WIRE_DAEMON_EXE=/tmp/interlock-release-v1/interlockd`. On Linux set the latter to the native executable's absolute path. The wire fixture can start and stop the daemon it owns. Keep 4840 free for that mode. An externally started fresh daemon is also supported when no executable is configured; that test mode skips the controlled outage and daemon restart steps.

For application browser checks, build Release first, install locked packages with `npm ci --prefix tests/browser`, and install Chrome with `npx --prefix tests/browser playwright install chrome`. Use the same owned-daemon environment variables as the wire gate, then run `npm test --prefix tests/browser`. Set `VIGIL_CAPTURE=1` for the five-viewport matrix and axe, `VIGIL_RECORD=1` for the actual workflow recording, and `VIGIL_LIGHTHOUSE=1` for the authenticated historian audit. An existing pinned daemon must be stopped before the browser harness starts its own. The harness uses a fresh local database and temporary randomized credentials.

## Requirements traceability

| Requirement | Implementation and verification |
|---|---|
| Contract provenance, types, exact IDs, access, subscription | Pinned blob and startup digest. Release wire test validates the 24 signals and reads negotiated intervals. |
| Startup outage, reconnect, disconnect provenance, no replay | Wire fixture with an owned daemon verifies startup fails safely, cached snapshots during outage, fresh session ID, and Idle after daemon restart. |
| Typed writes, availability and diagnostic state | Wire test exercises invalid value, invalid initial state, Initialize, Start and a timed stale injection. |
| Durable observations, quality, clock skew, bounded ingestion | SQLite and channel tests cover persistence, duplicates, reconnect identity, out-of-order timestamps, uncertain status, and pressure before consumption. |
| Trends and CSV | Bounded endpoint, deterministic extrema test, genuine accumulated telemetry and CSV assertions. |
| Alarms, acknowledgment and audit | Durable parcel fault projection, concurrent acknowledgment, transaction rollback, real stale-injection alarm and authenticated acknowledgment. |
| Independent archive and authorization | Deterministic generated catalogue, archive service dependency boundary, viewer denial, Engineer-only injection, Operator review, duplicate acknowledgment and account disabling. |
| Localization | ASP.NET Core locale selection and cookie persistence are covered by HTTP tests. The browser harness visits all five German workspaces, checks the document language, and captures localized workflows. |
| Five workspaces and responsiveness | The approved design is implemented in Blazor. Application browser evidence is recorded separately from the [design review](../design/review/REVIEW.md). |
| Reproducible CI | [Workflow definition](../.github/workflows/verify.yml) pins the Interlock release and includes locked restore, package advisory gate, backend and design checks. Hosted execution remains pending. |

## Performance procedure

The opt-in `BackendBenchmark` test runs an owned pinned simulator and actual ASP.NET Core host. It issues one speed-target write per second during a running parcel simulation, observes the matching value, and queries diagnostics and two history signals. Set `VIGIL_BENCH_OUT` to an absolute JSON output path. Set `VIGIL_BENCH_SECONDS` to 60 for the short workload or 900 for a bounded stability run.

Write-response, write-to-observed and HTTP timings use one Windows client monotonic clock. The observed interval includes polling. Commit gauges are sampled from the most recent SQLite batch and may repeat. CPU and working set in this fixture include the .NET test process and test runner. Keep the 60-second and 900-second runs separate. Browser workflows record client-observed link interruption and reconnect timing and a separate Lighthouse audit; these have different measurement boundaries.

## Troubleshooting

| Symptom | Check |
|---|---|
| Session keeps retrying | Verify the documented Interlock binary is running and that 4840 is visible from Windows loopback. Inspect the reported discovery or contract error. |
| Application launches with no accounts | Set `Vigil__BootstrapPassword` before first start with the intended data directory. The required length is 12–128 characters. |
| Login succeeds but a mutation returns 400 | Fetch a fresh token after login and send it with the current session and the `X-Vigil-CSRF` header. |
| Write reports unavailable or ambiguous | Inspect the live connection and observed equipment state. Only execute a new write after determining whether the earlier request took effect. |
| History query returns 422 | Request a smaller interval or a smaller set of signals, especially for raw CSV export. |
| Ingestion failure count rises | Check the database directory and local free space. Failed rows remain gaps. |
| Current read is marked cached or frozen | Check the OPC UA session and the recorder's application quality. Compare source timestamps in the same session rather than subtracting workstation and simulator clocks. |

The live journal projects sampled diagnostic observations. Short transitions can be missed between monitored samples. Network authentication, physical validation, regulated manufacturing and tamper-proof audit certification are outside this educational demonstrator.

## Checkpoint evidence

[Backend and wire verification with performance results](evidence/BACKEND.md) · [Design browser evidence](../design/review/screens/browser-checks.json)
