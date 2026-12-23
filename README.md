# Vitals

A light, native Windows dashboard for your PC's sensors: gauges, history charts, per-thread load bars and histograms,
built on the data **Libre Hardware Monitor** provides plus what **Windows** itself provides.

![Dashboard](../../blob/previews/dashboard.png?raw=true)

## What it shows

- **Dashboard**
  - Gauges for CPU load, CPU temperature, GPU load, GPU temperature and memory, plus GPU memory, CPU power and GPU power when your hardware reports them (as many as fit the window).
  - History charts: processor (load + temperature), graphics (load + temperature), network (download + upload), disks (read + write), memory and power. Hover a chart to read any moment.
  - Load bars for every logical processor, fans with their speed, drives with free space and drive temperatures, and a system card (uptime, processes, threads, disk active time, battery, power, GPU clock).
  - Your pinned sensors, each with its value and a small chart.
- **Sensors**: every sensor from Libre Hardware Monitor and Windows, grouped by hardware, with value, min, max and a small chart. Search, collapse groups, reset min / max. Click a sensor for its history chart, lowest / average / highest, and a histogram of the time it spent at each value. Pin any sensor to the dashboard.
- **Time range** in the top bar: 1 min, 5 min, 15 min or 1 h (up to the history you keep).

Click any gauge or chart to open its sensor in Sensors.

## Where the data comes from

| Data | Source |
|---|---|
| Temperatures, fans, power, voltages, clocks, GPU details, drive health | Libre Hardware Monitor's **Remote Web Server** (`http://localhost:8085/data.json`). Libre Hardware Monitor 0.9.x no longer has a WMI provider, so the web server is how it shares its sensors. |
| CPU load (total and per logical processor, same as Task Manager), effective clock, disk read / write / active time, network download / upload, GPU engine load and dedicated GPU memory, ACPI thermal zones, processes, threads | Windows performance counters (PDH, by their English names so they work on any Windows language) |
| Memory, drive space, uptime, battery | Windows APIs |

Without Libre Hardware Monitor, Vitals still shows everything Windows provides.

## Set up Libre Hardware Monitor (once)

1. Download Libre Hardware Monitor from https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases, unzip it and start `LibreHardwareMonitor.exe`. Click **Yes** when Windows asks for administrator rights. If it asks to install **PawnIO**, click **OK**: it needs that driver for temperatures and fans.
2. In Libre Hardware Monitor's menu bar, click **Options › Remote Web Server › Run**, so **Run** has a check mark.
3. **Options › Remote Web Server › Interface / Port** shows where it listens. The port is 8085 unless you changed it; if you use another port, open Vitals' **Settings** and type it, such as `http://localhost:9000`. The interface can be any of this PC's addresses: when nothing answers at the address in Settings, Vitals also tries `127.0.0.1` and each of this PC's own network addresses on the same port, and keeps using the one that answers (it looks again if that one stops, for example after the PC gets a new address).
4. If Windows Firewall asks about Libre Hardware Monitor, Vitals only needs it on this PC, so you can click **Cancel**.
5. To keep it running: tick **Options › Run On Windows Startup**, **Options › Start Minimized** and **Options › Minimize To Tray**.

If you turned on **Options › Remote Web Server › Authentication**, put the same user name and password in Vitals' Settings.

## Install

Download `Vitals.zip` from the newest release, unzip it anywhere and double-click `Vitals.exe`. Nothing else to install: it runs on the .NET Framework 4.8 that comes with Windows 10 and 11.

Vitals is portable: its settings are kept in `Vitals.settings.json` next to `Vitals.exe`, so the folder can be moved or copied to a USB drive, and nothing is written to the registry. Updates are downloaded into the same folder. Only if that folder can't be written to (for example inside Program Files) do settings go to `%APPDATA%\Vitals` instead; Settings › About says which. History is kept in memory only.

## Updates

Vitals checks this repository's releases when it starts and every 12 hours, and shows **Update to vX.Y.Z** in the top bar when there's a newer one. Nothing installs without your click. The repository is private, so checking needs a read-only GitHub token:

1. In Firefox, sign in to github.com, click your profile picture (top right) › **Settings**.
2. In the left list, at the very bottom, click **Developer settings** › **Personal access tokens** › **Fine-grained tokens** › **Generate new token**.
3. **Token name**: `Vitals updates`. **Expiration**: pick how long it should last.
4. **Repository access**: **Only select repositories** › choose `MikeLBN/vitals`.
5. **Permissions** › **Repository permissions** › **Contents**: **Read-only**.
6. Click **Generate token**, copy it, and paste it in Vitals › **Settings** › **Updates** › **GitHub token**.

Without a token, **Check for updates** opens the releases page in your browser.

## Light by design

- Native Windows: C# on the .NET Framework 4.8 built into Windows, Windows Forms with its own drawing (GDI+). No Node.js, no web view, no bundled runtime. One small exe.
- One background thread reads all sensors once per refresh (1 s by default); the window draws only when values change and not at all while minimized.
- When Libre Hardware Monitor isn't running, Vitals tries it again only every 5 seconds.
- Drive space is read every 10 seconds.
- Every build on GitHub Actions starts Vitals for 30 seconds and writes its memory and CPU use in the build log.

## Build

GitHub Actions builds, tests and publishes each release (`v1.0.N`). To build by hand on Windows: `build.bat` (or `build.bat test` to also run the tests). It uses Windows' own `csc.exe`; no SDK needed.

## Dependencies

- .NET Framework 4.8 (part of Windows 10 and 11): Windows Forms, System.Drawing (GDI+), System.Security (DPAPI, for the stored password and token), System.IO.Compression (updates)
- Windows APIs: PDH (performance counters), kernel32 (memory, uptime, battery), dwmapi (dark title bar), uxtheme, user32
- Libre Hardware Monitor (separate program, optional, MPL 2.0, https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), read over its Remote Web Server. No code of it is included.
- Build and tests: Windows' `csc.exe`, GitHub Actions (`actions/checkout`, `actions/upload-artifact`), the GitHub CLI for releases

## Disclaimer

Vitals was made by Claude (Anthropic's AI), directed by MikeLBN. It is provided as-is, without guarantees of any kind, express or implied, and without liability for any damage, data loss or other harm from using it. It only reads sensors; it never changes fan speeds, clocks or any other hardware setting.
