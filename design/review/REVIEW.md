# Vigil visual review

Open [the interactive prototype](index.html). It uses sample display data and local interactions. The preview runs from the folder as a standalone design artifact.

## Concepts

| Direction | Operational hierarchy | Trade-off |
|---|---|---|
| **Process console · selected** | Line state and data provenance lead into a wide parcel-flow diagram. Session health, commands, and recent events stay adjacent. | Operators can inspect the line and qualify a reading with little navigation. Dense records have their own dedicated views. |
| **Shift register** | The diagnostic event register occupies the primary reading column. A compact process map and command strip provide context. | Suits a shift handover or review desk. Alarm history competes with live equipment detail during supervision. |

[Process console](screens/operations-1440.png) · [Shift register](screens/shift-register-1440.png)

## Consolidated Process console design

| Workspace | Desktop | Narrow |
|---|---|---|
| Operations Overview | [1440 px](screens/operations-1440.png) | [390 px](screens/operations-390.png) |
| Historian & Trends | [1440 px](screens/historian-1440.png) | [390 px](screens/historian-390.png) |
| Alarm & Event Journal | [1440 px](screens/journal-1440.png) | [390 px](screens/journal-390.png) |
| Batch Archive Review | [1440 px](screens/archive-1440.png) | [390 px](screens/archive-390.png) |
| System Diagnostics & Validation | [1440 px](screens/diagnostics-1440.png) | [390 px](screens/diagnostics-390.png) |

Slate blue identifies navigation, actions, and neutral protocol readings. Status pills pair text with color. Numeric readings align on tabular digits and keep their units adjacent. Session health, source provenance, and the latest write response have separate visual locations. The historian gives the plot and cursor readings independent space. Active and cleared lifecycle states remain visible alongside acknowledgment. Archive provenance appears at workspace and record level.

At narrow widths a native workspace selector replaces the tab strip, content stacks, and data tables scroll inside named regions. The chart offers a keyboard-operable cursor slider. Confirmation and acknowledgment use native dialogs. The preview has no continuous motion. In the application, data updates should preserve focus and chart interactions should work with reduced motion.

## References

- Sartorius Biobrain Supervise pairs trends with run and unit context. Vigil uses record metadata next to the archive; the archive contains independently generated training observations. [Sartorius product documentation](https://www.sartorius.com/en/products/process-analytical-technology/process-control-automation/biobrain-supervise)
- AVEVA PI Vision supports multiple traces and contextual analysis together. Vigil pairs signal controls, a cursor, and readings with explicit quality gaps. [AVEVA PI Vision](https://www.aveva.com/en/products/aveva-pi-vision/)
- Siemens WinCC Unified distinguishes process trends, alarms, and system diagnostics. Vigil gives session and contract validation a dedicated workspace. [Siemens controls overview](https://docs.tia.siemens.cloud/r/en-us/v20/operating-unified-pc-rt-unified/controls-rt-unified/overview-of-controls-rt-unified?contentId=Mfd3BG_T0HTfBz5rpmbD4g)
- Ignition's journal retains alarm source, time and acknowledgment information. Vigil puts occurrence, lifecycle and reviewer state in adjacent columns. [Ignition alarm journal documentation](https://docs.inductiveautomation.com/docs/8.1/platform/alarming/alarm-journal)

The design uses an original parcel-flow schematic and layout. The tool used for Figma import reached its Starter-plan call limit, so the review uses rendered local HTML, CSS and JavaScript. [Browser capture evidence](screens/browser-checks.json)
