# Workstation evidence

The application captures use genuine persisted and live Interlock data. The archive workspace shows separately identified fictional training records. The recorder used Chrome against the compiled Blazor application with a fresh SQLite data directory and local test accounts.

| Workspace | Desktop | Narrow | Deutsch |
|---|---|---|---|
| Operations Overview | [1440 × 900](workstation/screens/operations-1440.png) | [390 × 844](workstation/screens/operations-390.png) | [Betriebsübersicht](workstation/screens/operations-de.png) |
| Historian & Trends | [1440 × 900](workstation/screens/historian-1440.png) | [390 × 844](workstation/screens/historian-390.png) | [Historian und Trends](workstation/screens/historian-de.png) |
| Alarm & Event Journal | [1440 × 900](workstation/screens/journal-1440.png) | [390 × 844](workstation/screens/journal-390.png) | [Alarm- und Ereignisjournal](workstation/screens/journal-de.png) |
| Batch Archive Review | [1440 × 900](workstation/screens/archive-1440.png) | [390 × 844](workstation/screens/archive-390.png) | [Chargenarchiv prüfen](workstation/screens/archive-de.png) |
| System Diagnostics & Validation | [1440 × 900](workstation/screens/diagnostics-1440.png) | [390 × 844](workstation/screens/diagnostics-390.png) | [Systemdiagnose und Validierung](workstation/screens/diagnostics-de.png) |

[Recorded workflow · 29 seconds](workstation/vigil-demo.webm) · [Recording run evidence](workstation/recording-run.json) · [Browser workflow and viewport evidence](workstation/browser-validation.json) · [Lighthouse report](workstation/lighthouse-historian.html) · [Lighthouse metrics](workstation/lighthouse-summary.json)

The recording follows an Operator through local sign-in, the independent archive while Interlock is offline, line initialization and start, historical CSV export, journal review after an Engineer injects a parcel jam, connection loss and recovery when the separate C++ process restarts, and archive comparison, persistent review and report download. The demonstration uses real browser interaction and a separately owned native simulator process.
