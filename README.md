<p align="center"><img src="docs/icon.png" width="128" alt="DiskSentry icon"></p>

# DiskSentry

**Finds what wears out your disks, shows how healthy they are, and checks and repairs them.** For Windows 10/11 (64-bit).

SSDs wear out from writing. DiskSentry watches which programs write how much to which disk, keeps a history, and shows how long your SSD lasts at that rate. It also reads every disk's health (SMART), explains it in plain words, and runs the usual checks and repairs.

## Screenshots

| | |
|---|---|
| ![Disks](docs/screenshots/1-disks.png) | ![What writes](docs/screenshots/2-what-writes.png) |
| ![Wear](docs/screenshots/3-wear.png) | ![Reduce writes](docs/screenshots/4-reduce-writes.png) |
| ![Check & repair](docs/screenshots/5-check-repair.png) | ![SMART, dark theme](docs/screenshots/6-smart-dark.png) |

## What it does

| Page | What you get |
|---|---|
| **Disks** | Every disk with health left, uncorrected errors, data written over its life, temperature, power-on time, Windows' own verdict, and a Good / Caution / Bad rating with the reasons. All SMART values (or the NVMe health log) with what each one means. Short and long SMART self-tests. |
| **What writes** | Live: which programs read and write right now, per second and in total (optionally per file). History: written per program for today, 7 days, 30 days or 12 months, per disk, with what each known program writes and what you can do about it. Windows' own "System" writes can be hidden. CSV export. |
| **Wear** | Health over time with a forecast line, the recent write rate, an estimate of how long the SSD lasts, and a chart of data written per day. |
| **Reduce writes** | Honest suggestions: the busiest programs with tips, Fast Startup, hibernation, page file (and why *not* to turn it off), TEMP folder on a hard disk, search indexing, Delivery Optimization, restore points. Fixes DiskSentry can do are one click and can be undone. |
| **Check & repair** | chkdsk check (read-only) and repair (the Windows drive is repaired at the next restart), TRIM for SSDs, defragment / analyze for hard disks, and a read-only surface scan that finds slow and unreadable blocks. |
| **Settings** | Tray alerts (a program writes more than X GB an hour, a disk gets more than X GB a day, health drops, a disk gets hot), with a list of programs to ignore and a choice of disks, start with Windows in the tray, theme, history length. |

Plus an HTML report of everything and self-update from GitHub releases.

## How the write tracking works

DiskSentry uses the Windows kernel trace (ETW) - the same source as Resource Monitor's Disk tab - so it sees real disk reads and writes per program and per disk. Most programs write into Windows' file cache and Windows writes that to the disk a few seconds later as "System"; DiskSentry also traces the file writes, so those delayed writes are credited to the program that made them.

It records while it runs. To build up a history, let it start with Windows and stay in the tray (Settings). The history is a few small files per day.

## Where the health data comes from

DiskSentry reads the health data straight from each drive: the NVMe health log for NVMe SSDs and the SMART attributes (with thresholds) for SATA SSDs and hard disks. So wear, errors, data written and temperature show even for drives Windows says little about, like Samsung SATA SSDs.

## smartctl (optional)

smartctl adds the exact units and names every maker uses, the self-test log and the short/long self-tests. DiskSentry uses **smartctl** from [smartmontools](https://www.smartmontools.org/) (free, open source, GPL). Click **Get full SMART** and DiskSentry downloads the newest release from the official smartmontools GitHub page into a `tools` folder next to `DiskSentry.exe`, checks the download, and unpacks it with 7-Zip if you have it (otherwise the official installer runs silently into that folder).

## Download

Get `DiskSentry-Setup-x.y.z.exe` (installer: own folder, Start menu entry, uninstall from Windows Settings) or `DiskSentry-win-x64.zip` (portable: unzip it into a folder of its own). The zip: from [Releases](https://github.com/polemarxos/DiskSentry/releases), unzip and run `DiskSentry.exe`. It is standalone (no .NET install needed) and needs administrator rights (to read the disks and the kernel trace).

## Data

Settings, the wear history (`wear.json`) and the write history (`history\`) are in `%AppData%\DiskSentry`. Nothing is sent anywhere; the only network access is the update check and the smartctl download.

## Build

```
dotnet build DiskSentry/DiskSentry.vbproj -r win-x64
dotnet test tests/DiskSentry.Tests/DiskSentry.Tests.vbproj
```

VB.NET, .NET 10, WinForms. The tests cover the logic that doesn't need Windows (SMART parsing, health rules, wear forecast, write history, alerts, suggestions, check results) and run on Linux too.

## License

MIT. smartctl (downloaded separately) is GPL.
