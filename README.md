<div align="center">
  <img src="assets/logo.png" alt="diode" width="96" />
  <h1>diode</h1>
  <p><b>One click and every monitor goes dark. One more and they're all bright again.</b></p>
  <p>
    <img src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6" alt="platform" />
    <img src="https://img.shields.io/badge/runtime-.NET%20Framework%204.8-512BD4" alt="runtime" />
    <img src="https://img.shields.io/badge/size-89.5%20KB-2ea44f" alt="size" />
    <img src="https://img.shields.io/badge/license-MIT-green" alt="license" />
  </p>
</div>

> [!TIP]
> **你的《世界计划》本地化知识库，为同人作者和考据党而生：[SekaiSync](https://github.com/omoinoki/sekaisync)**  
> **Your own *Project SEKAI* localization knowledge base, built for fan creators and lore enthusiasts: [SekaiSync](https://github.com/omoinoki/sekaisync)**
>
> 即将面向 DeepSeek Harness 插件生态针对性适配，欢迎各位豆腐人 Star 和共建。  
> Targeted adaptation for the DeepSeek Harness plugin ecosystem is coming soon. Fellow Tofus are welcome to star and contribute!


diode is an 89.5 KB Windows tray app that does one thing. Left-click the icon and every monitor plugged into the machine drops to minimum brightness. Left-click again and they all snap back to maximum. No sliders, no per-monitor panels, nothing adaptive.

diode 是一个 89.5 KB 的单一功能 Windows 托盘小程序：左键点一下图标，本机所有显示器一起压到最暗；再点一下，全部弹回最亮。没有滑块、逐屏面板，也没有任何自适应的东西。

## Why "diode"

A diode passes current one way and blocks it the other. Two states, no dial in between. Same deal here: darkest or brightest. It won't do 37% for you.

If you read Chinese internet slang, there's a second layer. 二极管 is what you call someone who sees everything in black and white with no shades of grey — "你这人真是个二极管". Naming this diode is a straight admission: yes, it's a diode, it has no nuance, and it isn't pretending to have any. After a decade of "smart adaptive brightness" that keeps guessing wrong, a tool that owns up to having exactly two states is a relief.

二极管正向导通、反向截止，两个状态，中间没有旋钮。因此"二极管"一词同时常被用来调侃一个人看问题非黑即白、毫无灰度。这个软件也一样：要么最暗，要么最亮——想要 37% 也没用，把它叫 “diode”其实就是在昭告天下：“对，我就是个二极管，没有也不打算装出灰度。”

在"自适应亮度"猜错了人类心思这么多年之后，多一个老老实实承认自己只有两个状态的工具，也许能让大家松口气。

## What it's actually for

Brightness tools usually get sold as eye-comfort accessories. This one isn't. It's for machines that have to keep working while nobody is looking at them.

Say an AI agent is driving your desktop, or a long job is running overnight. Locking the screen isn't available to you: it swaps you to the Winlogon desktop, drops DDC/CI handles, and can leave the whole run stuck on a UAC prompt nobody will click at 3 a.m. Leaving the monitors lit all night is the other kind of unbearable.

diode takes the third option. Picture off, session on. Brightness drops to the floor while the desktop, the handles and the login session stay exactly where they were. The agent carries on. The room stays dark.

亮度控制工具往往标榜护眼功能。但它偏不——它为无人值守却必须持续工作的设备而生。

当 AI 智能体操纵桌面或执行一项通宵运行的长程任务时，锁屏无异于自杀——它会把你切到 Winlogon、丢掉 DDC/CI 句柄，还可能让整个任务卡在一个凌晨三点没人点的 UAC 弹窗上。

当然，让显示器亮一整宿，对你的钱包和生物钟是另一种折磨。因此 diode 提供了一个新解法：画面熄掉，会话留着。亮度压到底，桌面、句柄、登录会话原封不动。智能体继续跑，房间光照可控。

## It won't lose a monitor

Most of these tools speak exactly one protocol. Any monitor that doesn't answer on it simply disappears from the UI, which is how you end up with a utility that controls three of your four monitors.

diode asks every monitor the same four steps, in order, on every single click (in a single enumeration pass, executed in parallel across monitors with transient DDC retry):

1. **DDC/CI** (`dxva2`): real backlight control. Optional contrast-to-zero (`VCP 0x12`) and power-off (`VCP 0xD6`).
2. **WMI** (`root\WMI`): the ACPI interface laptop panels expose.
3. **Gamma**: scales your existing calibrated LUT (preserving night light / color profiles) and restores it verbatim when brightening.
4. **Blackout overlay** (`WDA_EXCLUDEFROMCAPTURE`): click-through pure-black overlay invisible to GDI/DXGI/WGC screen capture — when HDR or drivers block Gamma (or when set to `always`), the physical screen goes pure black while AI agents still capture the bright desktop underneath.

Enumeration runs per click, so plugging in a projector halfway through a meeting doesn't need a restart.

主流的第三方显示器亮度控制工具大多钻单一协议的牛角尖，应答不上来的显示器，直接从界面里蒸发——于是你手里的工具反而阻止你便捷地将所有显示器调暗。

diode 对每一台显示器、每一次点击，都按同样的顺序进行单次枚举、多屏并行调度（DDC/CI 瞬时丢包自动重试 1 次）：

1. **DDC/CI**（`dxva2`）——真正改背光，可选联动对比度归零（`VCP 0x12`）与真断背光（`VCP 0xD6`）。
2. **WMI**（`root\WMI`）——笔记本内置屏暴露的 ACPI 接口。
3. **Gamma**——基于现有校色曲线等比缩放（保留夜间模式与校色），调亮时按原曲线精确还原。
4. **隐身黑幕**（`WDA_EXCLUDEFROMCAPTURE`）——点击穿透、对 GDI/DXGI/WGC 截屏完全隐身的纯黑遮罩。当 HDR 或驱动拒绝 Gamma（或设为 `always`）时，物理屏幕纯黑，AI 智能体仍能正常截取完整画面。

每次点击都重新枚举一遍，开会开到一半插上投影仪也不用重启。

## Install

Download `diode.exe`, drop it in any folder, double-click. That's the install.

It needs .NET Framework 4.8, which ships inside Windows 10 (1903+) and Windows 11. You already have it. No UAC prompt, no runtime download, no extra `.exe.config` or DLL sidecars.

> **Config location.** diode writes `config.ini` next to `diode.exe` when the directory is writable (portable mode). If dropped into a read-only folder such as `Program Files`, it automatically falls back to `%APPDATA%\diode\config.ini`.

下载 `diode.exe`，丢进任意文件夹，双击即可使用——绿色免安装，且不再生成多余的 `diode.exe.config` 或依赖 DLL。

它需要 .NET Framework 4.8（Win10 1903+ 与 Win11 内置），不弹 UAC，不下载运行时。

> **配置文件位置。** 所在目录可写时，diode 会将 `config.ini` 写在 exe 旁边（便携模式）；若放在 `Program Files` 等只读目录，会自动回退至 `%APPDATA%\diode\config.ini`。

## Usage

Left-click doesn't flip a flag blindly. It reads the current brightness first and picks a direction from there, so it stays correct even when something else moved your monitors in the meantime.

| Do this | Get this |
| --- | --- |
| Left-click the tray icon | toggle between darkest and brightest |
| Right-click the tray icon | menu: darkest, brightest, blackout mode (`auto`/`always`/`off`), run at startup, edit config, diagnostics, quit |
| `Ctrl+Alt+B` | toggle from anywhere (configurable; emergency `Ctrl+Alt+B` auto-arms if blackout is active without a valid hotkey) |

The tray icon and menu are Per-Monitor V2 aware, so they render sharply at 125% / 150% / 200%, and stay correct on mixed setups where one monitor runs 100% and another 150%.

按下左键并不会盲目地拨弄开关，它将读取当前亮度，再据此决定操作——所以就算中途有别的东西动过你的显示器，它也踩得准。

| 操作 | 结果 |
| --- | --- |
| 左键点托盘图标 | 在最暗和最亮之间切换 |
| 右键点托盘图标 | 菜单：最暗、最亮、隐身黑幕（自动/始终/关闭）、开机自启、编辑配置、诊断信息、退出 |
| `Ctrl+Alt+B` | 任意界面切换（可配置；若热键禁用/冲突但黑幕激活，自动临时注册 `Ctrl+Alt+B` 应急唤醒） |

托盘图标和菜单声明了 Per-Monitor V2 感知，125% / 150% / 200% 缩放下都清晰；一台 100%、另一台 150% 的混搭环境也各自正确。

## Configuration

First launch writes `config.ini` (next to the exe or in `%APPDATA%\diode\`). Edit it and save — `FileSystemWatcher` + mtime checks hot-reload it automatically without restarting.

| Key | Default | Meaning |
| --- | --- | --- |
| `Dim` | `0` | brightness for "darkest", 0–100. If 0 is too pitch black, 10–20 is the sane range. |
| `Bright` | `100` | brightness for "brightest" |
| `HotKey` | `B` | single key (defaults to `Ctrl+Alt+<key>`) or full combo like `Win+Shift+F12`; blank disables |
| `GammaMin` | `0.10` | how far the Gamma fallback dims, 0.02–1.0. Lower is darker. |
| `Blackout` | `auto` | capture-invisible blackout overlay: `auto` (failed monitors only) / `always` / `off` |
| `DdcContrast` | `0` | `1` saves and zeroes DDC/CI contrast (`VCP 0x12`) on dim, restores on brighten |
| `DdcPowerOff` | `0` | `1` sends DDC/CI `VCP 0xD6=0x04` power-off on dim (may trigger DP HPD relayout on some monitors) |
| `Notify` | `error` | tray balloon policy: `off` / `error` (default, no bright toast when dimming) / `all` |

首次启动会生成 `config.ini`（exe 同目录或 `%APPDATA%\diode\`）。保存后自动热重载，无需重启。

| 键 | 默认值 | 含义 |
| --- | --- | --- |
| `Dim` | `0` | "最暗"对应的亮度，0–100。嫌 0 太黑，10–20 是合理区间。 |
| `Bright` | `100` | "最亮"对应的亮度 |
| `HotKey` | `B` | 单键默认 `Ctrl+Alt+<键>`，也支持完整组合（如 `Win+Shift+F12`）；留空禁用 |
| `GammaMin` | `0.10` | Gamma 兜底能压到多暗，0.02–1.0，越小越暗 |
| `Blackout` | `auto` | `WDA_EXCLUDEFROMCAPTURE` 隐身黑幕：`auto`（仅失败屏兜底）/ `always` / `off` |
| `DdcContrast` | `0` | 设为 `1` 时暗态联动 DDC/CI 对比度归零（`VCP 0x12`），亮态还原 |
| `DdcPowerOff` | `0` | 设为 `1` 时暗态发送 DDC/CI `VCP 0xD6=0x04` 真断背光（部分 DP 屏会重排窗口） |
| `Notify` | `error` | 托盘气泡通知：`off` / `error`（默认，熄屏不闪白）/ `all` |

## Command line

When the tray app is running, CLI commands route through its single-instance Named Pipe IPC so the tray icon, saved LUT, and blackout overlays stay in sync.

```console
diode.exe --dim                    # set every monitor to Dim
diode.exe --bright                 # set every monitor to Bright
diode.exe --toggle                 # toggle between Dim and Bright
diode.exe --set 40                 # set every monitor to 40%
diode.exe --blackout on|off|toggle # control capture-excluded overlay (requires tray)
diode.exe --status [--json]        # print state and monitors (human-readable or JSON)
diode.exe --diag [--gui|silent]    # write diagnostics report to Desktop and print
diode.exe --version                # print version
diode.exe --help                   # print usage
```

托盘常驻时，CLI 命令会通过单实例 Named Pipe IPC 转发给托盘进程执行，保证图标状态、原始 Gamma 曲线与黑幕始终同步。

```console
diode.exe --dim                    # 切到配置的 Dim 亮度
diode.exe --bright                 # 切到配置的 Bright 亮度
diode.exe --toggle                 # 在明暗间切换
diode.exe --set 40                 # 把所有显示器设为 40%
diode.exe --blackout on|off|toggle # 控制隐身黑幕（需托盘常驻）
diode.exe --status [--json]        # 输出当前状态与显示器列表（支持 JSON）
diode.exe --diag [--gui|silent]    # 生成桌面诊断报告并输出到控制台（不阻塞脚本）
diode.exe --version                # 打印版本号
diode.exe --help                   # 打印帮助
```

## Known limitations

- **Gamma isn't a power switch.** It dims the picture, not the backlight. On a monitor with no DDC/CI (or when HDR blocks Gamma), the `WDA_EXCLUDEFROMCAPTURE` blackout overlay can turn OLED panels to true 0 nits while LCD backlights may still glow faintly.
- **DDC/CI is at the mercy of your hardware.** Plenty of KVMs, cheap HDMI adapters and docks eat the DDC channel. When that happens diode quietly falls back to WMI, Gamma, or blackout.
- **`WDA_EXCLUDEFROMCAPTURE` requires Windows 10 2004+ / Windows 11.** On older builds, the blackout overlay falls back to an ordinary black window visible in captures.

- **Gamma 不是电源开关。** 它压暗的是画面，不是背光。不支持 DDC/CI 或被 HDR 拦截 Gamma 的显示器可启用 `WDA_EXCLUDEFROMCAPTURE` 隐身黑幕（OLED 像素可彻底熄灭，LCD 背光仍可能微亮）。
- **DDC/CI 得看硬件脸色。** 不少 KVM、廉价 HDMI 转接头和扩展坞会吞掉 DDC 通道，这时 diode 会自动降级到 WMI、Gamma 或黑幕。
- **`WDA_EXCLUDEFROMCAPTURE` 需 Windows 10 2004+ / Windows 11。** 在更旧系统上会退化为会被截屏拍到的普通黑窗。

## Building & verification

Targets .NET Framework 4.8 with strict C# 5.0 (`<LangVersion>5</LangVersion>`), so it compiles with both `dotnet build` and stock Windows `csc.exe` (`build.bat`). The icon lives once at `assets/diode.ico` (24.05 KiB: DIB 16/24/32 + RGBA PNG 48 + 256-color indexed PNG 256) and is regenerated by pure-stdlib `build48/gen_icon.py`.

```console
python3 build48/gen_icon.py
dotnet build build48/diode.csproj -c Release
python3 tests/verify_binary.py
dotnet build tests/diode.Tests.csproj -c Release
```

On Windows 10/11, run the one-click hardware verification script (validates CLI, IPC, DDC/WMI/Gamma, and live `WDA_EXCLUDEFROMCAPTURE` capture invisibility, then restores original brightness):

```powershell
powershell -ExecutionPolicy Bypass -File scripts\verify-windows.ps1
```

目标框架是 .NET Framework 4.8 + 严格 C# 5.0（同时兼容 `dotnet build` 与 Windows 内置 `csc.exe`），图标统一放在 `assets/diode.ico`（24.05 KiB：16/24/32 DIB + 48 RGBA PNG + 256 索引 PNG），可通过零依赖脚本 `build48/gen_icon.py` 重新生成。Windows 10/11 真机验证可直接运行 `scripts\verify-windows.ps1`（自动校验体积、CLI、IPC、实时截屏隐身黑幕并在结束后恢复原亮度）。

## License

MIT. Use it however you like. Just don't blame the diode.
