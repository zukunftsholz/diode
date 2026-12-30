# Changelog

All notable changes to diode are recorded here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.2] - 2026-12-30

Fixed Windows 11 + AMD Radeon internal-display physical backlight desync and shrunk the binary to `83.0 KiB`.

### Fixed

- Switched internal-display brightness control to the official Windows Power Manager API (`powrprof.dll`:
  `PowerGetActiveScheme` + `PowerWriteACValueIndex`/`PowerWriteDCValueIndex` + `PowerSetActiveScheme`, with
  a 1-step nudge when the power-scheme index already matches the target) so the physical backlight stays
  in sync with the Windows 11 brightness slider. Keeps `WmiSetBrightness(Timeout=int.MaxValue)` as fallback.
- Added 200ms WMI write pacing (`wmiWriteLock`) and closed-loop post-settle verification
  (`Bright.VerifyAndReapplyWmi` at 380ms / 420ms, yielding to any newer user trigger or exit).
- Added unit test #17 covering bounced WMI brightness recovery.

### Changed

- Re-engineered `assets/diode.ico` (`24,626 B` → **`15,103 B`**, **-38.7%** vs v0.1.1): luminance-sorted
  palettes with `min(None, Adaptive)` zlib-9 IDAT, `16/24` 32bpp DIB, `32` lossless RGBA PNG-in-ICO,
  `48` 256-color indexed PNG, and `256` 128-color indexed PNG (`assets/logo.png` unchanged truecolor RGBA).
- Binary shrunk from `91,648 B` (89.5 KiB) to **`84,992 B` (83.0 KiB, -78.9% vs v0.0.1)**.

## [0.1.1] - 2026-12-30

Reliability fix for intermittent no-op cycles when toggling brightness rapidly.

### Fixed

- Added a 1.5s hardware settling window (`HardwareSettleMs = 1500`) after each apply so rapid toggles
  flip deterministically against the last commanded state instead of trusting bouncing ACPI/WMI or
  slow DDC/CI readback (`WmiMonitorBrightness.CurrentBrightness` observed bouncing back to old value
  for ~350ms on Windows 11).
- Subscribed both `NotifyIcon.MouseClick` and `NotifyIcon.MouseDoubleClick` (mutually exclusive in
  WinForms) so rapid 2nd left-clicks inside the 500ms double-click window are no longer dropped.
- Replaced drop-on-busy handling with 1-slot pending coalescing for interactive triggers and up to
  2000ms wait for IPC callers (`--dim`, `--bright`, `--toggle`, `--set`).
- Prevented startup async brightness probe from overwriting an early toggle, and reset the settling
  guard on `PowerModes.Resume`.
- Added unit test #16 covering stale/bouncing WMI readback during rapid toggles.

### Changed

- Binary size is `91,648 B` (89.5 KiB, still under 90 KiB).

## [0.1.0] - 2026-12-29

Major size reduction, reliability fixes, and agent-friendly features while keeping the single-exe, zero-dependency, two-state design.

### Changed

- Binary shrunk from `403,456 B` (394.0 KiB) to `90,112 B` (88.0 KiB, **-77.7%**) by rebuilding
  `assets/diode.ico` (372,526 B → 24,626 B, **-93.4%**) with hybrid DIB (16/24/32) + RGBA PNG (48)
  + 256-color indexed PNG (`PLTE+tRNS`, 256), eliminating duplicate `build48/diode.ico`, and disabling
  the superfluous `diode.exe.config` sidecar (`<GenerateSupportedRuntime>false</GenerateSupportedRuntime>`).
- Pinned `<LangVersion>5</LangVersion>` in `build48/diode.csproj` so `src/diode.cs` remains strictly
  compatible with stock Windows built-in `csc.exe`, and added `/r:System.Core.dll` to `build.bat`.
- Default tray notification mode changed to `Notify=error` so dimming no longer flashes a bright toast.

### Added

- Fourth control path: capture-invisible blackout overlay (`WDA_EXCLUDEFROMCAPTURE`) via `Blackout=auto|always|off`
  and tray submenu, with an automatic emergency `Ctrl+Alt+B` wake guard if blackout activates without a hotkey.
- Opt-in DDC/CI contrast-to-zero (`DdcContrast=1`, `VCP 0x12`) with restore and power-off (`DdcPowerOff=1`, `VCP 0xD6`).
- Single-instance Named Pipe IPC routing CLI commands (`--dim`, `--bright`, `--toggle`, `--set <0-100>`,
  `--blackout <on|off|toggle>`, `--status [--json]`, `--diag [--gui|silent]`, `--help`) through the resident tray.
- Flexible hotkey syntax in `HotKey` (single key defaults to `Ctrl+Alt+<key>`, or full combo like `Win+Shift+F12`).
- Automatic fallback to `%APPDATA%\diode\config.ini` when `diode.exe` sits in a read-only directory.
- `SessionEnding` cleanup (hides blackout, restores Gamma & contrast) and `PowerModeChanged` resume refresh.
- Automated verification suite (`tests/verify_binary.py`, `tests/diode.Tests.csproj` with 15 unit/IPC tests)
  and Windows hardware verification script (`scripts/verify-windows.ps1`).

### Fixed

- Fixed icon generator hardcoding `alpha=255` on downscaled corners (now 4×4 supersampled premultiplied alpha
  with transparent corners and valid 1-bit DIB AND masks).
- Fixed self-canceling Gamma fallback bug where read-ok/write-fail DDC monitors immediately undid `SetGamma`.
- Fixed Gamma dimming/restoration destroying color calibration and night light (now scales and restores saved LUT).
- Fixed missing `config.ini` hot-reload (`FileSystemWatcher` + mtime detection now updates labels and hotkeys live).
- Fixed double-enumeration on toggle (single pass), added parallel multi-monitor execution and transient DDC retry.
- Fixed `HICON` leak in `TrayIcon.Create` (`DestroyIcon` after clone), double-click toggle race, active display
  device filtering (`DISPLAY_DEVICE_ACTIVE`), WMI disposal, tooltip dangling `Ctrl+Alt+`, hotkey conflict reporting,
  `--diag` blocking popup when invoked from scripts/CI, and `IsAutoStart` executable path comparison.
- Fixed Named Pipe IPC on Windows `.NET Framework 4.8` by switching to explicit UTF-8 byte-length framing
  and `WaitForPipeDrain()` before `Disconnect()` (eliminating broken-pipe errors with `ReadToEnd()`).

## [0.0.1] - 2026-09-10

First public release.

### Added

- Tray app that drives every monitor attached to the machine. Left-click drops all of them
  to minimum brightness, left-click again brings them back to maximum.
- Three fallback paths per monitor, tried in order on every click: DDC/CI (`dxva2`),
  WMI (`root\WMI`), and a Gamma ramp fallback when neither answers. Monitors are re-enumerated
  per click, so hot-plugging a display needs no restart.
- Left-click reads current brightness before choosing a direction instead of flipping a flag.
- Right-click menu: darkest, brightest, run at startup, edit `config.ini`, diagnostics report, quit.
- `Ctrl+Alt+B` global hotkey, configurable.
- Per-Monitor V2 DPI awareness (embedded manifest): tray icon and menu render sharply at
  125% / 150% / 200%, including mixed-DPI multi-monitor setups.
- `config.ini` written next to the exe on first launch, hot-reloaded on save.
- Command line: `--diag`, `--set <0-100>`, `--version`.
- `diode.exe --diag` writes a report to the Desktop listing which control path each monitor took.

### Known limitations

- The Gamma fallback dims the picture, not the backlight. On a monitor without DDC/CI,
  "darkest" still glows faintly.
- DDC/CI depends on the monitor, cable, and any dock or KVM in between. When the channel is
  blocked, diode falls back to WMI or Gamma without complaining.
- `config.ini` is written next to the exe, so keep diode out of read-only directories
  such as `Program Files`. A failed write is silent.
