# Architecture and software requirements

```mermaid
flowchart LR
    Local[Blazor browser workstation] --> Auth[ASP.NET Core session and role checks]
    Auth --> Parcel[Parcel supervision service]
    Auth --> Review[Archive review service]
    Auth --> Queries[Historian, alarms and diagnostics]
    Parcel --> Ua[OPC UA client and session owner]
    Ua <-->|Anonymous loopback| Interlock[C++ parcel simulator]
    Ua --> Queue[Bounded channel]
    Queue --> Writer[Historian background service]
    Writer --> Db[(SQLite WAL)]
    Parcel --> Db
    Queries --> Db
    Review --> Db
    Review --> Catalog[Deterministic fictional record catalogue]
```

## Boundaries

- `Vigil.Core` defines the contract, typed readings, command parsing, trend reduction and deterministic archive catalogue.
- `Vigil.Host` composes ASP.NET Core auth and APIs. An Interactive Server circuit renders bounded snapshots and recorded queries. Mutations use same-origin API requests and refresh their antiforgery token. Application services enforce roles at the side effect. Integration owns the OPC UA session and persistence owns the SQLite schema, transactions and historian queue.
- `Vigil.Tests` runs xUnit fixtures and HTTP workflows through Kestrel. The opt-in wire test can own the actual published Interlock binary to exercise recovery.

The archive service depends on the catalogue and review persistence. Parcel command requests resolve through an allowlist for `Command`, `SpeedTarget`, and the Engineer-only test injection. No archive identifier or reading is accepted by that path. Alarm acknowledgments update review metadata and an audit entry together. Fault clearance comes from observed equipment signals.

## Blazor presentation

The Process Console keeps one horizontal workspace bar on desktop, with a named workspace selector at narrow widths. Parcel commands and archive annotations share the session framework and use distinct API routes. SignalR carries rendering events; browser writes still go through the authenticated HTTP endpoints. The circuit revalidates account status and cookie expiry. English uses the source strings and German uses a .NET resource file and the selected request culture.

Historian traces render as aligned SVG plots over the acquisition timestamp axis. Plot segmentation uses the raw query to prevent a reduced series from bridging a bad sample, missing interval, or session boundary. The accessible cursor and reading panel expose the inspected sample. Archive comparisons align by elapsed record time and format details using the chosen locale.

## Live data and recovery

Vigil pins the simulator endpoint to numeric loopback and validates the pinned contract at startup. Each session resolves the namespace URI, browses all 24 NodeIds, verifies scalar type and access metadata, reads initial values, and creates monitored items. The client records revised publishing and sampling intervals. It treats service-level write response status as authoritative and audits both attempts and outcomes. Transport failure after a request may leave its outcome uncertain.

Each observation carries the signal, exact OPC scalar encoding, unit, transport status, source timestamp, workstation acquisition timestamp, and session ID. OPC status, the device's Quality signal, connection state and locally observed source timestamp progression have distinct meanings. Source and acquisition clocks can differ. The client uses monotonic elapsed time to detect an unchanged source timestamp while connected. Keep-alive failure marks the prior session's readings cached. Backoff is bounded at 15 seconds. A replacement session re-resolves and resubscribes without replaying writes.

## Data and retention

SQLite stores one simulated equipment source. The identity is represented by the pinned contract and by the `Interlock` provenance in API exports. The SQLite WAL database and data protection keys live under `Vigil__Data` (default `data/runtime`). Keep this private local directory out of version control.

The 4,096-entry channel bounds memory. The worker collects batches of up to 256 observations on a 200 ms cadence and commits them in one transaction. Dropped observations and failed batches are counted. Each commit deduplicates session, signal, full source timestamp (or acquisition timestamp when absent), status, and value. Out-of-order observations remain queryable, but do not replace current signals or drive fault projections. Raw typed values store as invariant JSON scalar text, preserving the full UInt64 range. The database indexes signal and acquisition time and prunes observations after seven days in bounded chunks. Alarms, archive reviews and audit entries retain their separate timelines.

History uses the acquisition UTC axis for bounds and retains source timestamps separately. Select up to six signals in a seven-day window. Requests exceeding the raw scan or export budget return a request to narrow the range. Downsampling retains each bucket's minimum and maximum and one unknown-quality marker when present. Session IDs and UTC timestamps let a chart preserve reconnect boundaries and missing intervals. CSV exports are bounded and quote untrusted text.

## Local authorization

| Role | Capabilities |
|---|---|
| Viewer | Read permitted live, historical and archive records |
| Operator | Viewer access, parcel lifecycle writes and speed target, alarm acknowledgment, archive review |
| Engineer | Viewer access, OPC UA and ingestion diagnostics, audit, simulated diagnostic injection |
| Administrator | Viewer access and local user creation and enablement |

Roles are intentionally distinct for the demo. Passwords use ASP.NET Core's password hasher, account stamps are checked on authenticated requests, and disabling an account invalidates its sessions. Login is rate limited. Cookie mutations require antiforgery tokens. State changes and their corresponding audit rows are transactional where they share SQLite. A remote OPC UA Write and SQLite cannot share a transaction. An audited attempt without a corresponding outcome is visible after an interruption.

Vigil is intended for an isolated loopback demonstration. Its locally persisted data protection keys rely on the local account and filesystem. Session roles do not apply to direct OPC UA connections. The application audit journal is operational evidence and has ordinary local database mutability.

[OPC Foundation client implementation](https://github.com/OPCFoundation/UA-.NETStandard) · [SQLite provider I/O design](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/async) · [ASP.NET Core antiforgery](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0)
