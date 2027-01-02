# Vitals

A light, native Windows dashboard for your PC's sensors: live tiles, history charts, a small task manager,
other PCs on your network and a web page for any browser. It shows the data **Libre Hardware Monitor** reads
plus what **Windows** itself provides.

**Website:** https://mikelbn.github.io/vitals/ · **Download:** [Vitals.zip (newest release)](https://github.com/MikeLBN/vitals/releases/latest/download/Vitals.zip)

![Dashboard](https://raw.githubusercontent.com/MikeLBN/vitals/previews/dashboard.png)

## Install

Download [Vitals.zip](https://github.com/MikeLBN/vitals/releases/latest/download/Vitals.zip) from the newest release, unzip it anywhere and double-click `Vitals.exe`. Nothing else to install: it runs on the .NET Framework 4.8 that comes with Windows 10 and 11.

Vitals is portable: its settings are kept in `Vitals.settings.json` next to `Vitals.exe`, so the folder can be moved or copied to a USB drive, and nothing is written to the registry. Updates are downloaded into the same folder. Only if that folder can't be written to (for example inside Program Files) do settings go to `%APPDATA%\Vitals` instead; Settings › About says which. History is kept in memory only.

## Set up Libre Hardware Monitor (once)

1. Download Libre Hardware Monitor from https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases, unzip it and start `LibreHardwareMonitor.exe`. Click **Yes** when Windows asks for administrator rights. If it asks to install **PawnIO**, click **OK**: it needs that driver for temperatures and fans.
2. In Libre Hardware Monitor's menu bar, click **Options › Remote Web Server › Run**, so **Run** has a check mark.
3. **Options › Remote Web Server › Interface / Port** shows where it listens. The port is 8085 unless you changed it; if you use another port, open Vitals' **Settings** and type it, such as `http://localhost:9000`. The interface can be any of this PC's addresses: when nothing answers at the address in Settings, Vitals also tries `127.0.0.1` and each of this PC's own network addresses on the same port, and keeps using the one that answers (it looks again if that one stops, for example after the PC gets a new address).
4. If Windows Firewall asks about Libre Hardware Monitor, Vitals only needs it on this PC, so you can click **Cancel**.
5. To keep it running: tick **Options › Run On Windows Startup**, **Options › Start Minimized** and **Options › Minimize To Tray**.

If you turned on **Options › Remote Web Server › Authentication**, put the same user name and password in Vitals' Settings.

## What it shows

- **Dashboard** of live tiles in four sizes: small (1 by 1), wide (2 by 1), big (2 by 2) and big wide (4 by 2, showing all its details).
  - **Gauges**: CPU load, temperature, clock and power; GPU load, temperature, power and memory; memory; disk activity; battery.
  - **Charts**: processor, graphics, network, disks, memory, power and clock speeds. Hover a chart to read any moment.
  - **Cards**: load per logical processor, clock per core (with the bus clock), fans, drive space, drive health (temperature, life left, data written, hours on), each network adapter's speed, memory details (in use, committed, cached, kernel), battery (charge, time left, charge rate, wear, capacity, voltage) and system (uptime, processes, threads, handles, power plan).
  - Any sensor you pin from the Sensors page.
  - The bigger the tile, the more it shows. Small tiles show the main numbers (the network tile shows the busy adapter's download and upload). Big tiles add lowest, average and highest, related readings, per-core bars for the processor and a chart.
  - Hover a small, wide or big tile for a moment and it opens up with more (big wide tiles already show everything): lowest, average and highest, related readings and a bigger chart.
  - **Customize**: drag a tile to move it, like on the Windows 8 Start screen. An outline shows where it will land, and the tiles in the way slide along in reading order (to the right, then to the next row), filling empty slots on the way; tiles that aren't in the way and other groups stay still, and letting go keeps exactly what you see. Moving back puts everything back, and Esc cancels a drag. Empty slots inside a row stay empty, so you can leave gaps to organize tiles, and a row you move every tile out of is removed; while dragging, the free slots show faintly. Tiles you add go under the others.
  - **Groups**: right-click the dashboard › **New group…**, then drag tiles into it (or right-click a tile › **Move to group**). Click a group's heading to close or open it, drag the heading to move the whole group (Esc cancels), and right-click the heading to rename, move or remove it (removing a group keeps its tiles). Groups stand in columns, like the Windows 8 Start screen: drag a group by its name next to another one, to its left or right for a column of its own, or above or below it to share its column. A group is exactly as wide as its tiles (a long name is cut with …): drag a tile just past its right edge to make it wider (the groups beside it move over). Each column is as wide as its widest group; columns that don't fit the window go on the next row, and a phone shows groups one under the other. Groups and whether they're closed are kept in the settings file. Right-click a tile to make it **Small**, **Wide**, **Big** or **Big wide**, or **Remove tile**. Right-click anywhere and choose **Add tile** for anything you removed, or to place a tile again (each copy has its own size and settings, so one drive can be big and another small). Right-click a tile › **Settings…** to name it and choose what it shows (drives, disks, adapters, fans, cores, users, processes, chart lines); a single drive in a big Drives tile shows its space and its disk's read and write. **Top processes** (Add tile › Cards) lists the busiest processes, same names together, by CPU or memory. **Settings › Display › Scale to window** draws the tiles to the window's width (**Width**) or to fit all of it (**Window**), scaled to the columns they really use; a resize never rearranges them, groups stay side by side in one row, and rows can grow by dragging a tile past a group's right edge, for a small window or another screen. **Dash mode**: click the Vitals logo (or press F11) for fullscreen with the screen kept on; click it again or press Esc to leave. The web page has the same: click its logo, and leaving fullscreen ends it. **Minimize to tray** sends the minimized window to the notification area; click the icon to bring it back (sharing keeps running). **Settings › Display › Dashboard layout** has **Reset** (default tiles, no groups or pinned sensors), **Export…** and **Import…** (a `.json` file, for a backup or another PC).
  - A tile only shows when your PC reports that reading. A laptop with only integrated graphics gets GPU load, power and clock, but no GPU temperature gauge.
- **Sensors**: every sensor from Libre Hardware Monitor and Windows, grouped by hardware, with value, min, max and a small chart. Search, collapse groups, reset min / max. Click a sensor for its history chart, lowest / average / highest, and a histogram of the time it spent at each value. Pin any sensor to the dashboard. A filled pin marks pinned sensors and a small tiles mark shows sensors another dashboard tile already shows. Sensors that send no value are tinted red with **no data**, and **No data (N)** lists only those, so you can hide them in Libre Hardware Monitor.
- **Processes**, like a small Task Manager: **Apps** (programs with a window, with the window's title) above **Background processes**. Several instances of one program are one row with their totals (for example `firefox.exe ×12`); click its arrow to see each one. Columns: name, PID, CPU, memory (private working set), disk I/O and threads. Click a column to sort, type to search. Rows hold still while the pointer is on the list or a menu is open, so nothing moves away from your click. **Steady order** (next to the search box) keeps every row in its place while the numbers change; new processes go to the end of their section, and clicking a column heading sorts once more. Right-click a process or a group (or use the buttons) for **End task**, **End process tree**, **Set priority**, **Open file location** and **Copy name**; on a group these act on every instance, after asking. The Delete key ends the selection. The list refreshes only while the page is open. Network use per process isn't shown: Windows only gives it through a much heavier event trace.
- **Controls** (right-click › **Add tile** › **Controls**):
  - **Sound**: the output device (click to switch, like Windows' sound settings), volume (drag the bar or scroll the mouse wheel over the tile), mute, and media keys (previous, play/pause, next) for whatever is playing.
  - **PC**: the power plan (click to switch) and **Lock**, **Sleep**, **Restart**, **Shut down** (the last three ask first).
  - **FPS**: frames per second of the game or app in front (or the busiest one drawing when the one in front draws nothing), with its name, frame time and history. It counts DirectX 9 to 12 games and apps from the frames they hand to Windows (Event Tracing for Windows, as PresentMon does); OpenGL and most Vulkan games don't show. Windows lets only administrators read these events: run Vitals as administrator, or add your account to the **Performance Log Users** group once (in an administrator terminal: `net localgroup "Performance Log Users" %USERNAME% /add`, then sign out and in). It runs only while the FPS tile is on the dashboard or someone reads the sharing.
  - **Latency** (under Charts): round trip to your router and to the internet (1.1.1.1), pinged every 2 seconds while the tile is on the dashboard.
- **Time range** in the top bar: 1 min, 5 min, 15 min or 1 h (up to the history you keep).

Click any gauge or chart to open its sensor in Sensors.

## Watching other PCs

Make a shortcut to `Vitals.exe` with the other PC's address:

1. Right-click `Vitals.exe` › **Show more options** › **Create shortcut**.
2. Right-click the new shortcut › **Properties** › **Shortcut** tab.
3. In **Target**, after the closing quote, add a space and `--host` with the PC's name or IP, for example `"C:\Tools\Vitals\Vitals.exe" --host 192.168.1.20`.
4. Click **OK** and rename the shortcut, for example `Vitals - Office PC`.

On the other PC, either turn on **Settings › Sharing › Share this PC** in its Vitals (then you also get its Processes page, read-only), or run its Libre Hardware Monitor with **Options › Remote Web Server › Run** (then you get what Libre Hardware Monitor reads; no Windows counters from your own PC are mixed in).

| Option | What it does |
|---|---|
| `--host ADDRESS` | Watch another PC. Name or IP, with `:port` when it isn't the default (Vitals 8086, Libre Hardware Monitor 8085): `pc`, `192.168.1.20`, `pc:9000`. Vitals asks that PC's Vitals first, then its Libre Hardware Monitor. |
| `--user NAME`, `--password TEXT` | Sign-in for that PC's Libre Hardware Monitor, if its Authentication is on. |
| `--name TEXT` | Your name for that PC in the window title. Otherwise the title shows the PC's own name, for example `Vitals · OFFICE-PC (192.168.1.20)`. |
| `--help` | Shows this list. |

Each watched PC gets its own window and its own settings file next to the exe (`Vitals.192.168.1.20.settings.json`), so its tiles and window position are kept apart. Several windows can run at once; starting the same shortcut again brings its window to the front.

## Sharing this PC (optional, off by default)

**Settings › Sharing › Share this PC** makes Vitals answer on port 8086 (changeable):

- Other PCs' Vitals can watch this one with `--host`.
- Any browser on your network can open `http://<this PC's address>:8086` for the same dashboard: this PC's own tiles, sizes, groups, pins and scale setting, drawn by Vitals at the browser's size and refreshed every second, plus the Sensors and Processes lists. A phone gets its own columns at full size, upright or sideways, and compact lists. View-only, and it pauses while the browser tab is hidden.

**Allow actions** (Settings › Sharing, off by default) lets the web page and other Vitals windows use this PC's controls: volume, output, mute, media keys, power plan, lock, sleep, restart, shut down and End task. The web page then has a **Controls** tab and an **End** button on each process; a remote window's Sound and PC tiles and its Processes page work on this PC. A **Password** is optional: set one and every action needs it (the browser remembers it; Vitals keeps only a salted hash). Requests that a page of another website makes in a browser on your network are refused. With actions off, sharing is view-only. Vitals doesn't need administrator rights to share; it builds the shared data only while something is reading it.

**Windows Firewall**: when you turn sharing on, Windows Security may ask about Vitals. Tick **Private networks**, leave **Public networks** unticked, and click **Allow access** (Windows asks for administrator approval for that click). If you clicked Cancel: Start › type `Allow an app through Windows Firewall` › open it › **Change settings** › find Vitals › tick **Private** › **OK**. If your network is set to Public, set it to Private: Settings › Network & internet › Wi-Fi or Ethernet › your network › **Network profile type** › **Private network**.

![Web dashboard](https://raw.githubusercontent.com/MikeLBN/vitals/previews/web-dashboard.png)

## Where the data comes from

| Data | Source |
|---|---|
| Temperatures, fans, power, voltages, clocks, GPU details, drive health | Libre Hardware Monitor's **Remote Web Server** (`http://localhost:8085/data.json`). Libre Hardware Monitor 0.9.x no longer has a WMI provider, so the web server is how it shares its sensors. |
| CPU load (total and per logical processor, same as Task Manager), effective clock, disk read / write / active time, network download / upload, GPU engine load and dedicated GPU memory, ACPI thermal zones, processes, threads | Windows performance counters (PDH, by their English names so they work on any Windows language) |
| Memory (in use, committed, cached, kernel), handles, power plan, drive space, uptime, battery | Windows APIs |
| Processes: CPU, memory, I/O, threads | One `NtQuerySystemInformation` call per refresh, no process is opened to read them |

Without Libre Hardware Monitor, Vitals still shows everything Windows provides.

## Updates

Vitals checks the public releases of this repository when it starts and every 12 hours, and shows **Update to vX.Y.Z** in the top bar when there's a newer one. Click it to download and restart; nothing installs without your click. No GitHub account or token is needed, and only the version check goes to GitHub. **Settings › Updates** has **Check now**, **Releases** and **Check automatically**.

### Libre Hardware Monitor updates

At the same time, Vitals checks which Libre Hardware Monitor runs on this PC (the copy in its own folder, portable or not) against the newest release at [github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases). When a newer one is out, **Update LHM to vX.Y.Z** appears in the top bar, and **Settings › Updates › Libre Hardware Monitor** has **Update**. After you confirm, Vitals:

1. downloads the official zip from that page and checks it (the SHA-256 that GitHub lists for the file, and the version of the exe inside),
2. closes Libre Hardware Monitor, writes the new files over the old ones in the same folder and keeps its settings file (`LibreHardwareMonitor.config`),
3. starts it again, as administrator like before.

Libre Hardware Monitor runs as administrator, so Windows asks for permission once for steps 2 and 3. If a file can't be replaced, the old files are put back. If the update can't run (for example you answer No), Vitals opens the release page instead. Windows that watch another PC (`--host`) don't check.

## Light by design

- Native Windows: C# on the .NET Framework 4.8 built into Windows, Windows Forms with its own drawing (GDI+). No Node.js, no web view, no bundled runtime. One small exe.
- One background thread reads all sensors once per refresh (1 s by default); the window draws only when values change and not at all while minimized.
- When Libre Hardware Monitor isn't running, Vitals tries it again only every 5 seconds.
- Drive space is read every 10 seconds.
- The Processes page reads processes only while it's open. Sharing builds its data only while another PC or a browser is reading.
- A tile's opening animation runs a timer only while it moves.
- Every build on GitHub Actions starts Vitals for 30 seconds and writes its memory and CPU use in the build log.

## Build

GitHub Actions builds, tests and publishes each release (`v1.0.N`). To build by hand on Windows: `build.bat` (or `build.bat test` to also run the tests). It uses Windows' own `csc.exe`; no SDK needed.

## Dependencies

- .NET Framework 4.8 (part of Windows 10 and 11): Windows Forms, System.Drawing (GDI+), System.Security (DPAPI, for the stored Libre Hardware Monitor password), System.IO.Compression (updates)
- Windows APIs: PDH (performance counters), kernel32 (memory, uptime, battery, processes), psapi (handles, cache), powrprof (power plans, setting one), ntdll (process list), File Explorer (open file location), dwmapi (dark title bar), uxtheme, user32 (lock, media keys, idle time), wtsapi32 (who is signed in, at the PC or remote), Core Audio (output devices, volume, mute; the default device is set through Windows' own policy interface), Event Tracing for Windows (FPS: the DXGI and Direct3D 9 present events), ICMP ping (System.Net), shutdown.exe (restart, shut down)
- Sharing: a plain TCP listener from the .NET Framework (no IIS, no URL reservation); the web page is plain HTML and JavaScript inside the exe, with no libraries; its dashboard is a PNG that Vitals draws with the same code as its window (System.Drawing). Dash mode keeps the screen on with SetThreadExecutionState in the app, and with the browser's Wake Lock (or a tiny muted video on plain http) on the web page
- Fluent UI System Icons (Microsoft, MIT License, https://github.com/microsoft/fluentui-system-icons): every icon in the app and on the web page; their path data is built in. The license and copyright notice are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), which also comes in the release zip. The Vitals logo is its own.
- Libre Hardware Monitor (separate program, optional, MPL 2.0, https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), read over its Remote Web Server. No code of it is included.
- Website: plain HTML and CSS in `docs/`, served by GitHub Pages from the `docs` folder of `main`; its pictures come from the `previews` branch
- Build and tests: Windows' `csc.exe`, GitHub Actions (`actions/checkout`, `actions/upload-artifact`), the GitHub CLI for releases, Microsoft Edge (headless) for the web dashboard picture

## Disclaimer

Vitals was made by Claude (Anthropic's AI), directed by MikeLBN. It is provided as-is, without guarantees of any kind, express or implied, and without liability for any damage, data loss or other harm from using it. It reads sensors and never changes fan speeds, clocks or any other hardware setting. The Processes page can end processes and change their priority when you click those commands; ending the wrong process can lose unsaved work.
