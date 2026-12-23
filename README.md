# Vigil

Vigil is a .NET 10 supervisory workstation for a simulated industrial parcel line and a separate fictional bioprocess training archive. The C# host supervises the Interlock C++ simulator over OPC UA, persists telemetry in SQLite, and records authorized writes and supervisory reviews. The Blazor workstation presents live operations, persisted trends, alarm review, synthetic archive records, and system diagnostics in English and German.

[Architecture and requirements](docs/ARCHITECTURE.md) · [Pinned OPC UA contract](contracts/README.md) · [Validation and evidence](docs/VALIDATION.md) · [Approved design](design/review/REVIEW.md)

![Vigil Operations Overview with live simulator feedback](docs/evidence/workstation/screens/operations-1440.png)

[Engineering acceptance](docs/evidence/ACCEPTANCE.md) · [Desktop, mobile and German captures](docs/evidence/WORKSTATION.md) · [Genuine workflow recording](docs/evidence/workstation/vigil-demo.webm)

## Local quick start

Requirements are the pinned .NET 10 SDK (10.0.403) and, for live equipment, the pinned Interlock release. Start the existing Windows/WSL build in its own terminal when available.

```powershell
wsl -d Ubuntu-24.04 --exec /tmp/interlock-release-v1/interlockd
```

From Vigil, use PowerShell 7 and supply your own first-run administrator password.

```powershell
dotnet restore --locked-mode
$env:Vigil__BootstrapPassword = Read-Host -MaskInput 'Choose a local admin password'
dotnet run --project src/Vigil.Host --no-launch-profile
```

Open [the local Vigil workstation](http://127.0.0.1:5188/). Sign in as `admin` and open System Diagnostics & Validation to create separate local Viewer, Operator, and Engineer accounts. The bootstrap variable is needed before the first administrator exists. The archive remains available during a parcel simulator outage.

### Workstation workflows

1. Sign in as an Operator. Initialize the simulated line, wait for Ready, and request Start. The operations page shows the individual write result and subsequent controller feedback.
2. Open Historian & Trends. Select signals and a time range, zoom around the cursor, and export the stored samples. Each engineering unit has its own plotted scale.
3. Sign in as an Engineer to see connection history, queue occupancy, and audit details. An Engineer can trigger a simulated fault for validation. An Operator can review and acknowledge resulting alarms.
4. Open Batch Archive Review to compare independent fictional records, inspect quality annotations, and export a record report.

### Exercise the API

Get a cookie and token from `GET /api/session/token`. Send the token in `X-Vigil-CSRF` and the cookie with `POST /api/session/login` using a JSON body with `name` and `password`. Fetch a new token after authentication. Session cookies and CSRF tokens are scoped to the host and current identity. Use consistent host names across requests.

| Task | Endpoint |
|---|---|
| Inspect current and cached observations | `GET /api/operations` |
| Query or export stored readings | `GET /api/history?signals=Speed,Drive&from=<UTC>&to=<UTC>&csv=true` |
| Request a lifecycle write as Operator | `POST /api/operations/commands/Command` with integer `value` |
| Review a recorded alarm as Operator | `POST /api/alarms/{id}/acknowledge` |
| Review an archive record | `GET /api/archive/{id}` |
| Check link and ingestion as Engineer | `GET /api/diagnostics` |
| List local accounts as Administrator | `GET /api/users` |

All equipment and archive readings are educational simulations. The archive contains fictional recorder observations and review records. Vigil has no affiliation with Sartorius and makes no claim of physical equipment validation or regulatory compliance.

## Kurzbeschreibung

Vigil ist ein lokaler .NET-10-Leitstand zur Überwachung einer simulierten Paketsortieranlage. Die Anwendung liest OPC-UA-Signale, speichert Messwerte in SQLite und protokolliert Bedienhandlungen sowie Alarmquittierungen. Ein separates Archiv enthält fiktive historische Trainingsdaten zur Prüfung und Kommentierung. Die Anlage und die Archivdaten dienen ausschließlich der Demonstration.
