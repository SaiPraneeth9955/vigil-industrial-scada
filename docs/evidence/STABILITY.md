# Interlock live stability · 15 minutes

Release commit f90e60fbad58d6ee5dfec79fb1f1ca46b55d1545 supplied the previously verified backend binary for this workload. The real C++ Interlock daemon used pinned release 3776efdefaa52c546abb54237c65f2b7d3b9aaad and ran separately in Ubuntu 24.04 on WSL2. The xUnit host ran .NET 10.0.14 on Windows 11. The application and test harness shared the xUnit process for resource measurement. The Blazor browser workflows and recovery timing have separate evidence.

The continuous workload ran for 900.29 seconds and generated 900 client measurement rows. Each tick sent a real alternating speed target, polled the observed value, requested diagnostics, and queried two history signals over a growing interval. The run ended with 215,973 persisted observations, zero reported drops and zero reported failed observations. The observed ingest rate was 239.8 rows/s between the first and last metric samples. The sampled maximum queue depth was 48 of 4,096. Peak sampled process working set was 153.7 MiB, and process CPU averaged 8.6% of one logical core between samples.

| Stopwatch metric | p50 | p95 | p99 |
|---|---:|---:|---:|
| OPC UA Write response | 0.68 ms | 0.88 ms | 1.12 ms |
| Request to matching observed target | 171.35 ms | 327.54 ms | 1,416.18 ms |
| Diagnostics HTTP and JSON | 0.36 ms | 0.44 ms | 0.57 ms |
| Two-signal history HTTP and JSON | 47.19 ms | 93.44 ms | 101.07 ms |
| Sampled last historian commit | 4.50 ms | 15.60 ms | 17.66 ms |

The nearest-rank method uses `ceil(p × n)`. Observed target latency includes 150 ms polling and the HTTP path. Queue and last-commit results are sampled gauges. The growing query window includes progressively more data. The shorter benchmark and this stability run are separate workloads and cannot establish a performance improvement.

[Raw 15-minute measurements](backend-900s.json) · [Separate 60-second evidence](BACKEND.md) · [Percentile summary script](../../scripts/Summarize-Benchmark.ps1)

## Comparing the history measurements

Both workloads queried Speed and Drive from the workload start to the current request time, with a requested budget of 500 points per trace. The client stopwatch includes HTTP and JSON deserialization. The p95 was 7.90 ms over 60 measurements and 93.44 ms over 900 measurements. The longer run reached a much larger persisted dataset and a longer acquisition window. Both runs ended with 334 returned Speed plot rows. The measurements do not isolate SQLite scan time, downsampling, HTTP serialization, or client deserialization, so they establish a latency difference without assigning its cause. Peak working set and CPU include the test runner. Standalone host CPU and memory, sustained browser load, and synchronized transport-only latency were not measured.
