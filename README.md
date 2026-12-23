# Vigil

Vigil is a .NET 10 supervisory workstation for a simulated industrial parcel line and a separate fictional bioprocess training archive. The C# host supervises the Interlock C++ simulator over OPC UA, persists telemetry in SQLite, and records authorized writes and supervisory reviews. The Process console design is at the visual approval checkpoint.

[Design review](design/review/REVIEW.md) · [Architecture and requirements](docs/ARCHITECTURE.md) · [Pinned OPC UA contract](contracts/README.md) · [Validation and evidence](docs/VALIDATION.md)

![Process console design preview](design/review/screens/operations-1440.png)

## Local backend quick start

Requirements are the .NET 10 SDK and, for live equipment, the pinned Interlock release. Start the existing Windows/WSL build in its own terminal when available.

```powershell
wsl -d Ubuntu-24.04 --exec /tmp/interlock-release-v1/interlockd
```

From Vigil, use PowerShell 7 and supply your own first-run administrator password.

```powershell
dotnet restore --locked-mode
$env:Vigil__BootstrapPassword = Read-Host -MaskInput 'Choose a local admin password'
dotnet run --project src/Vigil.Host --no-launch-profile
```

Vigil listens on `http://127.0.0.1:5188`. The backend exposes an authenticated REST API. Use the local account `admin` and create a distinct Operator, Engineer, or Viewer when testing those workflows. The bootstrap variable is needed only before the first administrator exists. The archive remains available during a parcel simulator outage. The active browser design review is [a local prototype](design/review/index.html).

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
