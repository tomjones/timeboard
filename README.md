# Timeboard

A split-flap world clock screensaver for Windows. Each city gets a row on a departure board, and every
character sits on its own flap that flips when the time changes.

![Timeboard in the dark theme](docs/screenshots/dark.png)

![Timeboard in the light theme with the Barlow font, a 24-hour clock and sun and moon flaps](docs/screenshots/light.png)

## Install

1. Download `Timeboard-1.0.0.zip` from the [latest release](https://github.com/tomjones/timeboard/releases/latest) and extract it.
2. Double-click `Install.cmd`.

Timeboard becomes your screensaver and *Screen Saver Settings* opens. Click **Preview** to see it full screen.

It runs on Windows 10 and 11 and needs no administrator rights. The files are not code-signed, so Windows may
show "Windows protected your PC". Choose **More info**, then **Run anyway**.

To install by hand, put `Timeboard.scr` somewhere permanent, right-click it and choose **Install**.

## Settings

Open *Screen Saver Settings* and click **Settings…**. The board at the top of the dialog is live and follows
every change. Nothing is saved until you click **OK**.

![The Timeboard settings dialog on its Appearance page](docs/screenshots/settings.png)

| Page | What it sets |
|---|---|
| Cities | Up to 12 cities and the label each one shows. Search covers 176 cities and every Windows time zone. |
| Clock | 12 or 24 hours, seconds, weekday, date, UTC offset, and how day and night are shown. |
| Appearance | Theme, font, the highlight on your own time zone, and column headers. |
| Behavior | Flip speed, flap cycling, which displays show the board, width filling, and pixel shift. |

## What it does

- **Themes.** Dark, light, the Windows app theme, or light from 7 AM to 7 PM.
- **Fonts.** Eight to choose from. Bahnschrift ships with Windows and the other seven are built into the file.
- **Day and night.** Cities where it is night show in gray, or each row ends in a sun or moon flap.
- **Your time zone.** The row for this PC's time zone is highlighted.
- **Any screen.** Each monitor is measured on its own. Flaps are sized to the screen height, and blank flaps
  fill the width, so the board spans a laptop panel and an ultrawide monitor alike.
- **Burn-in protection.** The board moves a few pixels every minute.

![Timeboard filling a 3440 by 1440 monitor](docs/screenshots/ultrawide.png)

## Uninstall

Double-click `Uninstall.cmd`. Your settings are kept. To delete them as well, run `Uninstall.cmd -Purge` from a
terminal.

## Troubleshooting

- **The screensaver never appears.** Windows may be turning the screen off first. In *Settings > System >
  Power*, set the screen to turn off later than the screensaver's wait time.
- **Something else is wrong.** A screensaver cannot show error messages, so Timeboard writes them to
  `%LOCALAPPDATA%\Timeboard\timeboard.log`.
- **Settings.** They live in `%APPDATA%\Timeboard\settings.json`. Delete the file to start over.

## Build from source

You need the .NET SDK 6 or later. The project targets .NET Framework 4.8, which Windows includes.

```powershell
dotnet build src\Timeboard\Timeboard.csproj -c Release
src\Timeboard\bin\Release\net48\Timeboard.exe /selftest
```

The build writes `Timeboard.scr` next to `Timeboard.exe`. From WSL, `./build.sh` runs the same build with the
Windows SDK and copies the result to `dist/`.

[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) describes the code, the command-line switches and the tools that
render the board to PNG files.

## License

Timeboard is released under the [MIT License](LICENSE). The seven bundled fonts are under the SIL Open Font
License; [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists them.
