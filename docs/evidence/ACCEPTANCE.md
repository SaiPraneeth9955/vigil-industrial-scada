# Vigil engineering acceptance

Vigil implements the approved Process Console as an Interactive Server Blazor workstation on .NET 10. The five workspaces use live OPC UA observations, durable SQLite records, or clearly labelled fictional archive data. The archive uses an independent record catalogue and review persistence. Its routes only inspect records, annotate reviews, acknowledge recorded diagnostics, and export reports.

## Engineering verification

- The genuine pinned Interlock C++ daemon was started independently in Ubuntu 24.04 on WSL2. The wire suite verified all 24 contract nodes and negotiated subscription intervals, an unavailable endpoint at startup, authorized individual Write results and observed feedback, stale data, actual diagnostic alarms, reconnect with a fresh session, and historian survival across a Vigil restart.
- Release xUnit passed 23 tests with zero failures. Its opt-in benchmark case was skipped in that regression and passed separately during the stability run. Backend regression exercises typed contracts, invalid sessions and roles, antiforgery, timestamp handling, bounded ingestion, database failure and recovery, duplicates, transactional rollback, concurrent acknowledgment, and archive capability isolation.
- Chrome exercises the deployed Blazor route and authenticates against the real ASP.NET Core host. The end-to-end workflow creates local accounts, verifies viewer restrictions, operates the simulated line, exports persisted telemetry, inspects and acknowledges a real parcel alarm, interrupts and restores Interlock, and compares, annotates and exports a fictional archive record.
- Application validation covers 1920 × 1080, 1440 × 900, 1280 × 720, 1024 × 768 and 390 × 844. German coverage includes the five desktop workspaces and persisted language selection. The historian cursor was exercised with the keyboard. Chrome 159 completed 30 axe scans across the English viewport matrix and five German desktop views with zero violations. The Chrome and axe results apply to the recorded routes, roles, states and sizes. Screen-reader coverage and accessibility conformance are outside this evidence.
- Locked NuGet restore, direct and transitive NuGet vulnerability checks, npm advisory audits, Gitleaks and a committed-text privacy scan are release gates. The repository contains a pinned Interlock CI workflow. Hosted execution requires the repository to be published or attached to an authorized remote.

[Workstation capture and verification index](WORKSTATION.md) · [Release xUnit results](release-tests.json) · [Requirements traceability and troubleshooting](../VALIDATION.md)

## Performance scope

The same release foundation was exercised by two separate recorded workloads. The one-minute run captured 14,592 persisted observations. The 15-minute run captured 215,973, with zero reported drops or failed observations, 239.8 rows/s between samples, 48 peak sampled queue entries out of 4,096, and a 93.44 ms p95 two-signal historian request over a growing query window. Its p95 OPC UA Write response was 0.88 ms. CPU and memory figures belong to the combined xUnit test process and host. The separate browser run observed cached mode after 930 ms and connected Idle feedback after the daemon restart in 101 ms, including the test harness and workstation poll cadence. Lighthouse recorded 100 performance, 100 accessibility and 100 best practices in the authenticated historian run, with 1.19 s LCP and zero measured CLS. Each dataset retains its own conditions and percentile method.

[60-second backend benchmark](BACKEND.md) · [15-minute stability workload](STABILITY.md) · [Browser and Lighthouse evidence](WORKSTATION.md)

## Operating boundaries

Vigil is a local engineering demonstration. It uses anonymous OPC UA on numeric loopback. Application roles protect Vigil actions, and authenticated sessions use local application cookies. SQLite audit history is locally writable by the account that owns the data directory. A bounded subscription can miss a transient equipment transition, and source and acquisition clocks may diverge. Protocol identifiers and raw SDK detail text keep their original form. Educational archive records cannot actuate equipment.

The local repository is ready for source review and hosted workflow execution once public publication is authorized.
