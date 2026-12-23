# Backend checkpoint evidence

On Windows 11 with .NET 10.0.14 and the existing Ubuntu 24.04 WSL2 Interlock release, the Release xUnit run passed **23 of 23 tests**, including the opt-in wire and benchmark tests. The wire test ran the backend over HTTP and supervised the pinned C++ simulator through OPC UA. It confirmed all 24 subscribed nodes, command validation, authorized Initialize and Start, real speed feedback, stale injection, alarm acknowledgment, cached readings during interruption, a replacement session after daemon restart and persistent readings after a Vigil restart.

The wire run also exposed a startup exception from the SDK when no daemon was listening. The final run exercised the corrected backoff behavior. Earlier test fixture runs also exposed cookie redirect behavior and Windows SQLite pool cleanup in tests. The final HTTP suite covered the corrected behavior.

## Measured one-minute workload

The host operated a continuously running parcel line and requested 60 alternating speed targets over 60.35 seconds. Its revised publishing interval was 100 ms during the wire verification. Times below use the backend benchmark's client monotonic clock. Percentiles use nearest rank, `ceil(p × n)`, on 60 client observations.

| Metric | p50 | p95 | p99 |
|---|---:|---:|---:|
| OPC UA Write response | 0.69 ms | 0.90 ms | 0.95 ms |
| Write request to observed target, with polling | 324.72 ms | 329.81 ms | 1,402.12 ms |
| Diagnostics HTTP request and JSON read | 0.35 ms | 0.43 ms | 0.57 ms |
| Two-signal history HTTP query and JSON read | 3.85 ms | 7.90 ms | 8.71 ms |
| Sampled latest historian batch commit | 4.80 ms | 15.14 ms | 16.42 ms |

The final sample reported **14,592 persisted observations** and zero drops or failed observations. The largest observed queue depth was 48 of 4,096. The peak sampled working set was 168.8 MiB for the combined test runner and in-process host. The test runner and host averaged about 6.9% of one logical core between the first and last samples.

Write-to-observed includes the HTTP path and 150 ms polling cadence. Commit durations are sampled gauges rather than a complete commit distribution. The reported queue maximum is the maximum at sample times. The benchmark is intentionally short and does not measure browser rendering, a standalone host's resources, or a 15-minute stability window.

[Raw JSON observations](backend-60s.json) · [Reproduction and limitations](../VALIDATION.md)
