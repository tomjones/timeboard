# Architecture

Timeboard is one WPF program on .NET Framework 4.8 with no NuGet packages. A screensaver is an `.exe` renamed
to `.scr`, so the build produces `Timeboard.exe` and copies it to `Timeboard.scr`.

## Source layout

Everything is under `src/Timeboard`.

| Folder | Namespace | What it holds |
|---|---|---|
| `Core` | `Timeboard.Core` | Settings and their JSON file, the city catalog, time zones, command-line parsing, the log, and `BoardModel`, which turns settings and an instant into columns and row text. No UI. |
| `Board` | `Timeboard.Board` | The board itself: colors, fonts, geometry, the flap animation and `SplitFlapBoard`, the element that draws it all. |
| `Host` | `Timeboard.Host` | The full-screen windows, the preview inside *Screen Saver Settings*, and a windowed mode for development. |
| `Config` | `Timeboard.Config` | The settings dialog and the city picker. |
| `DevTools` | `Timeboard.DevTools` | Offscreen rendering to PNG and the self tests. |

`Program.cs` parses the command line and starts the matching runner.

## How Windows starts it

| Switch | Meaning |
|---|---|
| `/s` | Run full screen. |
| `/p <hwnd>` | Draw the small preview inside the window `<hwnd>`. |
| `/c` or `/c:<hwnd>` | Open the settings dialog, owned by `<hwnd>` when given. |
| none | Open the settings dialog. |

Switches ignore case and accept `-` in place of `/`.

## The board

`BoardModel.BuildLayout` lists the columns for the current settings: city, hours, minutes and whichever
optional columns are on. `BoardModel.BuildRows` gives each row its text for one instant. The text of a
column is always exactly as long as its number of cells, so one character is one flap.

`BoardGeometry` places the cells. Every length is a multiple of the cell width, and every edge is snapped to
a whole device pixel so flaps stay sharp at any display scaling. The cell width is the largest that fits
88% of the width and 82% of the height, capped so a flap is never taller than one eighth of the screen.
A board limited by its height has width to spare; `BoardGeometry.SpareCells` counts how many more cells fit,
and the board adds that many blank cells to the city column. Each monitor is measured separately.

`SplitFlapBoard` owns one `DrawingVisual` per flap and redraws only the flaps that are flipping. It listens
to `CompositionTarget.Rendering` only while something animates and ticks once a second, just after the
second changes. `FlapCell` holds the state of one flap: with realistic cycling on, a flap steps through its
drum of characters, as a mechanical unit does.

`FlapRenderer` draws a flap as two flat halves with a gap between them. A flip folds the old top half down
onto the gap, then unfolds the new bottom half from it. Characters are cached outlines, centered on the
gap. The sun and moon are drawn shapes that stand in for two characters the font does not have.

`BoardPalette` holds the two themes. `BoardFonts` maps the font setting to typefaces: Bahnschrift comes from
Windows, and the other seven are `.ttf` files in `Assets/Fonts`, embedded as resources.

## Settings

`TimeboardSettings` is serialized with `DataContractJsonSerializer` to `%APPDATA%\Timeboard\settings.json`.
That serializer skips constructors, so defaults are applied in an `OnDeserializing` callback and a member
missing from the file keeps its default. `Normalize` repairs anything a hand-edited file could contain.
Enums are stored as numbers, so existing members must never be renumbered.

The settings dialog edits a copy and writes nothing until **OK**. Its preview is a real `SplitFlapBoard`. The
preview panel is far wider for its height than any screen, so the dialog asks `SpareCells` how many blank
cells the board gets on the primary display and shows that board scaled down.

## Development switches

Each accepts `--settings <file>` to use a settings file other than your own.

| Switch | What it does |
|---|---|
| `/w` | The board in a 1280 × 720 window. Esc closes it. |
| `/render <out.png>` | Draw the board offscreen. Options: `--width`, `--height`, `--scale`, `--theme`, `--utc`, `--flip`, `--preview`. |
| `/render-config <out.png>` | Draw the settings dialog. Options: `--page`, `--screen`, `--width`, `--height`, `--scale`, `--utc`. |
| `/render-addzone <out.png>` | Draw the city picker. Options: `--query`, `--width`, `--height`, `--scale`. |
| `/selftest` | Run the self tests. The exit code is 0 when all pass. `--out <file>` also writes the results to a file. |

`/s`, `/c` and a launch with no switch take over the screen or edit your real settings. For automated runs,
use the offscreen switches.

## Scripts

The shell scripts run from WSL and drive the Windows build.

| Script | What it does |
|---|---|
| `build.sh` | Copies `src/` to the Windows temp folder, builds there with the Windows .NET SDK, and copies the result to `dist/Timeboard.scr`. MSBuild is unreliable on WSL paths. |
| `tools/tb.sh` | Runs the latest build with the offscreen switches. |
| `tools/render.sh` | Renders one PNG to a WSL path. |
| `qa/render-all.sh` | Renders the whole visual test matrix from the settings in `qa/settings` into `qa/renders`. |
| `tools/make_icon.py` | Regenerates the app icon. Needs Pillow and the Bahnschrift font. |
| `tools/package.ps1` | Builds the release zip. Runs in PowerShell on Windows. |

## Constraints

- .NET Framework 4.8 lacks the runtime support for some newer C# features: no `init` accessors, records,
  default interface methods, `Index` or `Range`, and no `System.Text.Json`.
- The program is a single file, so anything it needs at run time is embedded as a resource.
- A screensaver must never show an error dialog over a locked desktop. Unhandled errors go to
  `%LOCALAPPDATA%\Timeboard\timeboard.log` and the process exits quietly.
