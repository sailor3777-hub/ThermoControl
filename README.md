# ThermoControl

A small Windows hardware monitor and fan controller in the spirit of the classic SpeedFan,
built on [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)
so it works with current motherboards, CPUs and graphics cards.

## Features

- **Readings** – detection log, per-thread CPU usage, fan speeds, temperatures with trend icons, voltages
- **Fan control** – tick a fan to take it over and hold a fixed percentage, or give a temperature sensor
  a curve in Configure and pick the fans that follow it ("Automatic fan speed"). A fan that follows several
  sensors runs at the highest of their speeds. Fans are handed back to the BIOS on exit
- **All sensors** – every value the library exposes, with min/max
- **Charts** – 15 minutes of history for any sensor
- **Tray icon** showing a temperature of your choice

## Requirements

- Windows 10/11 x64 with .NET Framework 4.7.2 or newer (included in Windows)
- Administrator rights (requested at start)
- The [PawnIO](https://pawnio.eu/) driver for motherboard and CPU sensors

## Build

No SDK is needed – the C# compiler that ships with Windows is used.

```powershell
.\build.ps1
```

The first build runs `restore.ps1`, which downloads LibreHardwareMonitorLib and its dependencies
from nuget.org into `lib\`. The result is `bin\ThermoControl.exe`.

## Notes

- Do not let ThermoControl and another fan tool (FanControl, vendor utilities) control the same fan.
- If the process is killed, controlled fans keep their last percentage until reboot or the next start.
- Current AMD graphics cards are driven through AMD ADLX (part of the Radeon driver). Percentages below
  the card's minimum are raised to it, 0 % turns on Zero RPM, and the hottest curve point stays at 100 %.
  The previous driver curve is written back on exit, or on the next start after a kill.
- Settings are stored in `%AppData%\ThermoControl\settings.ini`.

LibreHardwareMonitorLib is licensed under MPL-2.0 and is not included in this repository.
