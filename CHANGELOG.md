# Changelog

## 1.3.2

- Fixed: programs that only read many files (for example a disk cleaner analyzing folders) could show gigabytes of writes. Windows' own file system writes ($LogFile, $Mft, page file) are now always counted as System, and Windows' delayed cache writes are credited to a program only within 90 seconds of its own write and only while it is running.

## 1.3.1

- New installer, `DiskSentry-Setup-1.3.1.exe`: puts DiskSentry in its own folder (only for you, no administrator needed for the install), with a Start menu entry and an uninstaller. The zip is still there; both update themselves.

## 1.3.0

- Alerts: choose which disks get write alerts (Settings > Alerts, untick a disk) and keep a list of programs that never alert, for example your browser.
- Right-click a program on "What writes" to stop (or restart) alerts about it.

## 1.2.3

- "Reduce writes" no longer lists System (Windows' own writes) or the browser cache sizes. Clearing a cache doesn't lower writes - the browser fills it again.

## 1.2.2

- System's writes never trigger the tray alerts now, whether "Hide System" is ticked or not.

## 1.2.1

- With "Hide System" on, System's writes also don't trigger the tray alerts (a program writing too much in an hour, a disk getting too much in a day).

## 1.2.0

- "What writes" has a "Hide System" box (on by default): Windows' own writes are left out of the list and the totals, so the programs you can do something about stand out. Untick it to see System again; it is still recorded.

## 1.1.0

- Disk health, wear, errors, data written and temperature are now read straight from the drives (NVMe health log and SATA SMART), so they show without smartctl - for example the health of Samsung SATA SSDs, which Windows doesn't report.
- New "Errors" column and "Errors (uncorrected)" line: replaced, pending and unreadable sectors, media errors and Windows' uncorrected read/write errors.
- SMART thresholds are read too, so a value below the maker's failure limit is flagged.
- DiskSentry saves its own history every 5 minutes instead of every minute, so its own writes stay around 1 MB a day.
- Scrolling pages can now be scrolled to the very end (the last line was cut off).
- The Disks page shows where the data came from (the drive itself, smartctl or Windows); the disk list takes only the room it needs.

## 1.0.0

- First version.
- Disks: health, wear left, data written, temperature and power-on time for every disk, with every SMART value explained in plain words. Uses Windows' own counters, and smartctl (downloaded on request into the tools folder) for the full picture.
- What writes: live table of which programs write and read on which disk, plus history per day, 7 days, 30 days and 12 months. Windows' delayed cache writes are credited to the program that made them.
- Wear: health over time with a forecast of how long the SSD lasts at your write rate, and a chart of data written per day.
- Reduce writes: suggestions with one-click fixes that can be undone (Fast Startup, hibernation, TEMP folder, search indexing) and tips for the busiest programs.
- Check & repair: chkdsk check and repair, TRIM for SSDs, defragment for hard disks, read-only surface scan, SMART self-tests.
- Tray alerts (optional) when a program writes a lot, a disk gets a lot in a day, health drops or a disk gets hot. Start with Windows in the tray.
- HTML report, light and dark theme, self-update from GitHub.
