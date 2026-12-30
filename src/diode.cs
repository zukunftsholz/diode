// diode - 一键把本机全部显示器调到最暗 / 最亮
// 控制链路：DDC/CI(外接显示器) -> WMI(笔记本内置屏) -> Gamma 软件调暗(兜底) -> WDA_EXCLUDEFROMCAPTURE 隐身黑幕
// 目标框架：.NET Framework 4.8，严格 C# 5.0 语法（兼容 Windows 内置 csc.exe），单文件，无需安装

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Management;
using Microsoft.Win32;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("diode")]
[assembly: AssemblyProduct("diode")]
[assembly: AssemblyCompany("diode contributors")]
[assembly: AssemblyDescription("One click: every monitor to darkest. Another: back to brightest.")]
[assembly: AssemblyCopyright("Copyright (c) 2026 diode contributors")]
[assembly: AssemblyVersion("0.1.2.0")]
[assembly: AssemblyFileVersion("0.1.2.0")]
[assembly: AssemblyInformationalVersion("0.1.2")]
[assembly: InternalsVisibleTo("diode.Tests")]

namespace diode
{
    // 版本号唯一来源：改这里，然后同步 build48/diode.csproj、CHANGELOG.md 与 README
    internal static class AppInfo
    {
        public const string Version = "0.1.2";
    }

    internal static class Platform
    {
        public static bool IsWindows
        {
            get { return Environment.OSVersion.Platform == PlatformID.Win32NT; }
        }
    }

    internal static class JsonUtil
    {
        public static string Escape(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20)
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)ch);
                        else
                            sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }
    }

    // ---------------- Win32 ----------------
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int left, top, right, bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szPhysicalMonitorDescription;
        }

        public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll")]
        public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern bool GetMonitorInfo(IntPtr hmon, ref MONITORINFOEX mi);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        [DllImport("dxva2.dll")]
        public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, ref uint pdwNumberOfPhysicalMonitors);
        [DllImport("dxva2.dll")]
        public static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);
        [DllImport("dxva2.dll")]
        public static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, PHYSICAL_MONITOR[] pPhysicalMonitorArray);
        [DllImport("dxva2.dll")]
        public static extern bool GetMonitorBrightness(IntPtr hMonitor, ref uint pdwMinimumBrightness, ref uint pdwCurrentBrightness, ref uint pdwMaximumBrightness);
        [DllImport("dxva2.dll")]
        public static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);
        [DllImport("dxva2.dll")]
        public static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte bVCPCode, out uint pvct, out uint pdwCurrentValue, out uint pdwMaximumValue);
        [DllImport("dxva2.dll")]
        public static extern bool SetVCPFeature(IntPtr hMonitor, byte bVCPCode, uint dwNewValue);

        [DllImport("gdi32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr CreateDC(string lpszDriver, string lpszDevice, string lpszOutput, IntPtr lpInitData);
        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        public static extern bool GetDeviceGammaRamp(IntPtr hDC, ushort[] lpRamp);
        [DllImport("gdi32.dll")]
        public static extern bool SetDeviceGammaRamp(IntPtr hDC, ushort[] lpRamp);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        // WinExe 没有控制台，命令行调用时先挂到父进程的控制台再输出
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool AttachConsole(int dwProcessId);
        public const int ATTACH_PARENT_PROCESS = -1;

        [DllImport("powrprof.dll")]
        public static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);
        [DllImport("powrprof.dll")]
        public static extern uint PowerReadACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid settingGuid, out uint acValueIndex);
        [DllImport("powrprof.dll")]
        public static extern uint PowerReadDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid settingGuid, out uint dcValueIndex);
        [DllImport("powrprof.dll")]
        public static extern uint PowerWriteACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid settingGuid, uint acValueIndex);
        [DllImport("powrprof.dll")]
        public static extern uint PowerWriteDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid settingGuid, uint dcValueIndex);
        [DllImport("powrprof.dll")]
        public static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);
        [DllImport("kernel32.dll")]
        public static extern IntPtr LocalFree(IntPtr hMem);

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }
        [DllImport("kernel32.dll")]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS sps);

        public static readonly Guid GUID_VIDEO_SUBGROUP = new Guid("7516b95f-f776-4464-8c53-06167f40cc99");
        public static readonly Guid GUID_VIDEO_BRIGHTNESS = new Guid("aded5e82-b909-4619-9949-f5d71dac0bcb");

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
        [DllImport("shcore.dll")]
        public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
        public const int MDT_EFFECTIVE_DPI = 0;
        public const uint MONITOR_DEFAULTTONEAREST = 2;

        // 实测当前线程的 DPI 感知级别（PerMonitorV2 下返回 2）
        [DllImport("user32.dll")]
        public static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")]
        public static extern int GetAwarenessFromDpiAwarenessContext(IntPtr value);

        public const int WM_HOTKEY = 0x0312;
        public const int WM_DISPLAYCHANGE = 0x007E;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        public const int DISPLAY_DEVICE_ACTIVE = 0x00000001;

        public const byte VCP_CONTRAST = 0x12;
        public const byte VCP_POWER_MODE = 0xD6;

        public const uint WDA_NONE = 0x00000000;
        public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_TOPMOST = 0x00000008;
        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_NOACTIVATE = 0x08000000;
    }

    // ---------------- 显示器条目 ----------------
    internal class MonItem
    {
        public string DeviceName = "";      // \\.\DISPLAY1
        public string DisplayName = "";     // 显示器友好名
        public string InstancePath = "";    // MONITOR\XXX\...
        public Rectangle Bounds = Rectangle.Empty;
        public List<IntPtr> Physical = new List<IntPtr>();
        public List<string> PhysicalDesc = new List<string>();
        public List<uint[]> PhysicalRanges = new List<uint[]>(); // 每句柄 [min, cur, max]，失败则为 null
        public bool Ddc;                    // DDC/CI 可用
        public uint Min, Max, Cur;
        public bool Wmi;                    // WMI 可用
        public bool WmiFallback;            // WMI 是兜底匹配上的（ID 对不上）
        public string Status = "";          // 本次操作结果
    }

    internal class ApplyResult
    {
        public int TargetPercent;
        public bool IsDark;
        public int TotalCount;
        public int DdcCount;
        public int WmiCount;
        public int GammaCount;
        public int FailedCount;
        public List<string> FailedDeviceNames = new List<string>();
        public List<string> BlackoutDevices = new List<string>();
        public bool BlackoutActive;
        public bool BlackoutExcludedFromCapture;
        public string Summary = "";
    }

    // ---------------- 硬件后端与黑幕接口 ----------------
    internal interface IDisplayBackend
    {
        List<MonItem> Enumerate();
        void Release(List<MonItem> mons);
        bool SetDdcBrightness(IntPtr hPhysical, uint value);
        bool GetVcp(IntPtr hPhysical, byte code, out uint current, out uint max);
        bool SetVcp(IntPtr hPhysical, byte code, uint value);
        bool SetWmiBrightness(MonItem mon, int percent, bool forceFirst);
        bool GetGammaRamp(string deviceName, ushort[] ramp);
        bool SetGammaRamp(string deviceName, ushort[] ramp);
        bool ProbeGamma(string deviceName);
    }

    internal interface IBlackoutController
    {
        bool Active { get; }
        bool ExcludedFromCapture { get; }
        int ScreenCount { get; }
        bool Apply(List<Rectangle> boundsList);
        void Hide();
    }

    // ---------------- DPI ----------------
    internal static class Dpi
    {
        // 主显示器（进程所在线程）的缩放比例，WinForms 的 SystemFonts 也是按它返回的
        public static float SystemScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    float v = g.DpiX / 96f;
                    if (v < 0.75f || v > 5f) return 1f;
                    return v;
                }
            }
            catch { return 1f; }
        }

        // 鼠标当前所在显示器的缩放比例（多屏不同 DPI 时按那块屏来渲染菜单）
        public static float ScaleAtCursor()
        {
            if (!Platform.IsWindows) return SystemScale();
            try
            {
                Native.POINT pt = new Native.POINT();
                pt.X = Cursor.Position.X;
                pt.Y = Cursor.Position.Y;
                IntPtr hmon = Native.MonitorFromPoint(pt, Native.MONITOR_DEFAULTTONEAREST);
                uint dx, dy;
                if (hmon != IntPtr.Zero && Native.GetDpiForMonitor(
                        hmon, Native.MDT_EFFECTIVE_DPI, out dx, out dy) == 0 && dx > 0)
                {
                    float v = dx / 96f;
                    if (v >= 0.75f && v <= 5f) return v;
                }
            }
            catch { }
            return SystemScale();
        }
    }

    // ---------------- 托盘图标（HiDPI + 修复 HICON 泄漏） ----------------
    internal static class TrayIcon
    {
        // 通知区域基准 16px，乘当前系统缩放后挑最接近的候选尺寸，避免拉伸模糊。
        public static int PickSize()
        {
            int want = (int)Math.Round(16f * Dpi.SystemScale());
            if (want <= 16) return 16;
            if (want <= 20) return 20;
            if (want <= 24) return 24;
            if (want <= 28) return 28;
            if (want <= 32) return 32;
            if (want <= 40) return 40;
            if (want <= 48) return 48;
            if (want <= 64) return 64;
            if (want <= 80) return 80;
            return 128;
        }

        // 按 32px 坐标系绘制二极管符号：亮态=琥珀发光，暗态=灰蓝
        public static Bitmap Render(int size, bool dark)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            float u = size / 32f;
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color body = dark ? Color.FromArgb(110, 128, 178) : Color.FromArgb(255, 178, 44);
                if (!dark)
                {
                    using (SolidBrush glow = new SolidBrush(Color.FromArgb(60, 255, 178, 44)))
                        g.FillEllipse(glow, 3f * u, 2f * u, 26f * u, 28f * u);
                }
                using (SolidBrush br = new SolidBrush(body))
                {
                    g.FillRectangle(br, 3.5f * u, 14.9f * u, 7.5f * u, 2.2f * u);   // 左引线
                    g.FillRectangle(br, 26f * u, 14.9f * u, 2.5f * u, 2.2f * u);    // 右引线
                    PointF[] tri = new PointF[]
                    {
                        new PointF(10.5f * u, 7f * u),
                        new PointF(10.5f * u, 25f * u),
                        new PointF(21.5f * u, 16f * u)
                    };
                    g.FillPolygon(br, tri);                                          // 三角
                    g.FillRectangle(br, 22.8f * u, 7f * u, 3.2f * u, 18f * u);       // 竖条
                }
            }
            return bmp;
        }

        public static Icon Create(bool dark)
        {
            int picked = PickSize();
            using (Bitmap bmp = Render(picked, dark))
            {
                IntPtr h = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(h))
                        return (Icon)tmp.Clone();
                }
                finally
                {
                    if (Platform.IsWindows && h != IntPtr.Zero)
                    {
                        try { Native.DestroyIcon(h); } catch { }
                    }
                }
            }
        }
    }

    // ---------------- 热键解析 ----------------
    internal class HotKeySpec
    {
        public bool Enabled;
        public uint Modifiers;
        public uint VirtualKey;
        public string DisplayText = "";
        public string Error = "";

        public static HotKeySpec Parse(string raw)
        {
            HotKeySpec spec = new HotKeySpec();
            if (raw == null) return spec;
            string trimmed = raw.Trim();
            if (trimmed.Length == 0) return spec;

            string[] rawParts = trimmed.Split('+');
            List<string> parts = new List<string>();
            for (int i = 0; i < rawParts.Length; i++)
            {
                string p = rawParts[i].Trim();
                if (p.Length > 0) parts.Add(p);
            }
            if (parts.Count == 0) return spec;

            uint mods = 0;
            List<string> modNames = new List<string>();
            string keyToken;
            if (parts.Count == 1)
            {
                // 兼容 v0.0.1：单个按键名默认配合 Ctrl+Alt
                mods = Native.MOD_CONTROL | Native.MOD_ALT;
                modNames.Add("Ctrl");
                modNames.Add("Alt");
                keyToken = parts[0];
            }
            else
            {
                for (int i = 0; i < parts.Count - 1; i++)
                {
                    string m = parts[i].ToUpperInvariant();
                    if (m == "CTRL" || m == "CONTROL")
                    {
                        if ((mods & Native.MOD_CONTROL) == 0) modNames.Add("Ctrl");
                        mods |= Native.MOD_CONTROL;
                    }
                    else if (m == "ALT")
                    {
                        if ((mods & Native.MOD_ALT) == 0) modNames.Add("Alt");
                        mods |= Native.MOD_ALT;
                    }
                    else if (m == "SHIFT")
                    {
                        if ((mods & Native.MOD_SHIFT) == 0) modNames.Add("Shift");
                        mods |= Native.MOD_SHIFT;
                    }
                    else if (m == "WIN" || m == "SUPER")
                    {
                        if ((mods & Native.MOD_WIN) == 0) modNames.Add("Win");
                        mods |= Native.MOD_WIN;
                    }
                    else
                    {
                        spec.Error = "无效的修饰键: " + parts[i];
                        return spec;
                    }
                }
                if (mods == 0)
                {
                    spec.Error = "缺少修饰键";
                    return spec;
                }
                keyToken = parts[parts.Count - 1];
            }

            uint vk;
            string keyLabel;
            if (!TryParseKey(keyToken, out vk, out keyLabel))
            {
                spec.Error = "无效的热键: " + keyToken;
                return spec;
            }

            spec.Enabled = true;
            spec.Modifiers = mods;
            spec.VirtualKey = vk;
            spec.DisplayText = string.Join("+", modNames.ToArray()) + "+" + keyLabel;
            return spec;
        }

        private static bool TryParseKey(string token, out uint vk, out string label)
        {
            vk = 0;
            label = "";
            if (string.IsNullOrEmpty(token)) return false;
            string u = token.Trim().ToUpperInvariant();
            if (u.Length == 1)
            {
                char c = u[0];
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                {
                    vk = (uint)c;
                    label = u;
                    return true;
                }
                return false;
            }
            if (u.StartsWith("F") && u.Length <= 3)
            {
                int num;
                if (int.TryParse(u.Substring(1), out num) && num >= 1 && num <= 24)
                {
                    vk = (uint)(0x70 + (num - 1));
                    label = "F" + num;
                    return true;
                }
                return false;
            }
            switch (u)
            {
                case "SPACE": vk = 0x20; label = "Space"; return true;
                case "PAUSE": vk = 0x13; label = "Pause"; return true;
                case "ESC":
                case "ESCAPE": vk = 0x1B; label = "Esc"; return true;
                case "HOME": vk = 0x24; label = "Home"; return true;
                case "END": vk = 0x23; label = "End"; return true;
                case "INS":
                case "INSERT": vk = 0x2D; label = "Insert"; return true;
                case "DEL":
                case "DELETE": vk = 0x2E; label = "Delete"; return true;
                case "PGUP":
                case "PAGEUP": vk = 0x21; label = "PageUp"; return true;
                case "PGDN":
                case "PAGEDOWN": vk = 0x22; label = "PageDown"; return true;
                default: return false;
            }
        }
    }

    // ---------------- Win32 硬件后端实现 ----------------
    internal class Win32DisplayBackend : IDisplayBackend
    {
        public List<MonItem> Enumerate()
        {
            List<MonItem> list = new List<MonItem>();
            if (!Platform.IsWindows) return list;

            try
            {
                Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate (IntPtr hMon, IntPtr hdc, ref Native.RECT rc, IntPtr data)
                {
                    MonItem m = new MonItem();
                    Native.MONITORINFOEX mi = new Native.MONITORINFOEX();
                    mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFOEX));
                    if (Native.GetMonitorInfo(hMon, ref mi))
                    {
                        m.DeviceName = mi.szDevice;
                        m.Bounds = new Rectangle(
                            mi.rcMonitor.left,
                            mi.rcMonitor.top,
                            mi.rcMonitor.right - mi.rcMonitor.left,
                            mi.rcMonitor.bottom - mi.rcMonitor.top);
                    }
                    else
                    {
                        m.Bounds = new Rectangle(rc.left, rc.top, rc.right - rc.left, rc.bottom - rc.top);
                    }

                    // 通过适配器名找到该显示器对应的活动 PnP 设备 ID
                    Native.DISPLAY_DEVICE dd = new Native.DISPLAY_DEVICE();
                    dd.cb = Marshal.SizeOf(typeof(Native.DISPLAY_DEVICE));
                    for (uint i = 0; Native.EnumDisplayDevices(null, i, ref dd, 0); i++)
                    {
                        if (!string.Equals(dd.DeviceName, m.DeviceName, StringComparison.OrdinalIgnoreCase)) continue;
                        string fallbackName = "";
                        string fallbackId = "";
                        bool pickedActive = false;
                        for (uint j = 0; ; j++)
                        {
                            Native.DISPLAY_DEVICE mdd = new Native.DISPLAY_DEVICE();
                            mdd.cb = Marshal.SizeOf(typeof(Native.DISPLAY_DEVICE));
                            if (!Native.EnumDisplayDevices(dd.DeviceName, j, ref mdd, 0)) break;
                            if (j == 0)
                            {
                                fallbackName = mdd.DeviceString;
                                fallbackId = mdd.DeviceID;
                            }
                            if ((mdd.StateFlags & Native.DISPLAY_DEVICE_ACTIVE) != 0)
                            {
                                m.DisplayName = mdd.DeviceString;
                                m.InstancePath = mdd.DeviceID;
                                pickedActive = true;
                                break;
                            }
                        }
                        if (!pickedActive)
                        {
                            m.DisplayName = fallbackName;
                            m.InstancePath = fallbackId;
                        }
                        break;
                    }
                    if (string.IsNullOrEmpty(m.DisplayName)) m.DisplayName = m.DeviceName;

                    // 物理监视器句柄 (DDC/CI)
                    uint n = 0;
                    if (Native.GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, ref n) && n > 0)
                    {
                        Native.PHYSICAL_MONITOR[] pm = new Native.PHYSICAL_MONITOR[n];
                        if (Native.GetPhysicalMonitorsFromHMONITOR(hMon, n, pm))
                        {
                            for (int k = 0; k < pm.Length; k++)
                            {
                                m.Physical.Add(pm[k].hPhysicalMonitor);
                                m.PhysicalDesc.Add(pm[k].szPhysicalMonitorDescription);
                                uint mn = 0, cu = 0, mx = 0;
                                if (Native.GetMonitorBrightness(pm[k].hPhysicalMonitor, ref mn, ref cu, ref mx) && mx > mn)
                                {
                                    m.PhysicalRanges.Add(new uint[] { mn, cu, mx });
                                    m.Ddc = true;
                                    m.Min = mn;
                                    m.Max = mx;
                                    m.Cur = cu;
                                }
                                else
                                {
                                    m.PhysicalRanges.Add(null);
                                }
                            }
                        }
                    }
                    list.Add(m);
                    return true;
                }, IntPtr.Zero);
            }
            catch { }

            // WMI 映射
            try
            {
                List<string> paths = new List<string>();
                List<int> currents = new List<int>();
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\WMI", "SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementBaseObject item in col)
                    {
                        using (item)
                        {
                            string inst = Convert.ToString(item["InstanceName"]);
                            int cur = 0;
                            try { cur = Convert.ToInt32(item["CurrentBrightness"]); } catch { }
                            paths.Add(inst == null ? "" : inst);
                            currents.Add(cur);
                        }
                    }
                }
                for (int i = 0; i < paths.Count; i++)
                {
                    MonItem target = Bright.MatchMonitor(list, paths[i]);
                    if (target == null && paths.Count == 1)
                    {
                        // 只有一路 WMI 亮度、又匹配不上时，挂到唯一没有硬件 DDC 的那台
                        foreach (MonItem m in list)
                        {
                            if (!m.Ddc) { target = m; target.WmiFallback = true; break; }
                        }
                    }
                    if (target != null)
                    {
                        target.Wmi = true;
                        if (!target.Ddc) { target.Cur = (uint)currents[i]; target.Min = 0; target.Max = 100; }
                    }
                }
            }
            catch { }

            return list;
        }

        public void Release(List<MonItem> mons)
        {
            if (!Platform.IsWindows || mons == null) return;
            try
            {
                foreach (MonItem m in mons)
                {
                    if (m.Physical.Count == 0) continue;
                    Native.PHYSICAL_MONITOR[] pm = new Native.PHYSICAL_MONITOR[m.Physical.Count];
                    for (int i = 0; i < m.Physical.Count; i++) pm[i].hPhysicalMonitor = m.Physical[i];
                    Native.DestroyPhysicalMonitors((uint)pm.Length, pm);
                    m.Physical.Clear();
                }
            }
            catch { }
        }

        public bool SetDdcBrightness(IntPtr hPhysical, uint value)
        {
            if (!Platform.IsWindows) return false;
            try { return Native.SetMonitorBrightness(hPhysical, value); }
            catch { return false; }
        }

        public bool GetVcp(IntPtr hPhysical, byte code, out uint current, out uint max)
        {
            current = 0;
            max = 0;
            if (!Platform.IsWindows) return false;
            try
            {
                uint vct;
                return Native.GetVCPFeatureAndVCPFeatureReply(hPhysical, code, out vct, out current, out max);
            }
            catch { return false; }
        }

        public bool SetVcp(IntPtr hPhysical, byte code, uint value)
        {
            if (!Platform.IsWindows) return false;
            try { return Native.SetVCPFeature(hPhysical, code, value); }
            catch { return false; }
        }

        private static readonly object wmiWriteLock = new object();
        private static long lastWmiWriteTick = 0;
        private const long WmiMinWriteGapMs = 200;

        private static bool SetPowerSchemeBrightness(int percent)
        {
            uint target = (uint)Math.Max(0, Math.Min(100, percent));
            IntPtr pGuid = IntPtr.Zero;
            try
            {
                if (Native.PowerGetActiveScheme(IntPtr.Zero, out pGuid) != 0 || pGuid == IntPtr.Zero)
                    return false;
                Guid scheme = (Guid)Marshal.PtrToStructure(pGuid, typeof(Guid));
                Guid sub = Native.GUID_VIDEO_SUBGROUP;
                Guid setting = Native.GUID_VIDEO_BRIGHTNESS;

                Native.SYSTEM_POWER_STATUS sps;
                bool onBattery = Native.GetSystemPowerStatus(out sps) && sps.ACLineStatus == 0;

                uint curVal = 0;
                uint readRc = onBattery
                    ? Native.PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out curVal)
                    : Native.PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out curVal);
                if (readRc == 0 && curVal == target)
                {
                    uint nudge = target > 0 ? target - 1 : 1;
                    uint nrc = onBattery
                        ? Native.PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, nudge)
                        : Native.PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, nudge);
                    if (nrc == 0) Native.PowerSetActiveScheme(IntPtr.Zero, ref scheme);
                }

                uint writeRc = onBattery
                    ? Native.PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, target)
                    : Native.PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, target);
                if (writeRc != 0) return false;
                return Native.PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0;
            }
            catch { return false; }
            finally
            {
                if (pGuid != IntPtr.Zero) Native.LocalFree(pGuid);
            }
        }

        public bool SetWmiBrightness(MonItem m, int percent, bool forceFirst)
        {
            if (!Platform.IsWindows) return false;
            lock (wmiWriteLock)
            {
                long freq = System.Diagnostics.Stopwatch.Frequency;
                if (lastWmiWriteTick != 0 && freq > 0)
                {
                    long elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - lastWmiWriteTick) * 1000L / freq;
                    if (elapsedMs >= 0 && elapsedMs < WmiMinWriteGapMs)
                        Thread.Sleep((int)(WmiMinWriteGapMs - elapsedMs));
                }

                // 优先走 Windows 电源管理器官方 API（与系统亮度滑块一致，避免 AMD/Win11 下 WmiSetBrightness 背光不同步）
                if (SetPowerSchemeBrightness(percent))
                {
                    lastWmiWriteTick = System.Diagnostics.Stopwatch.GetTimestamp();
                    return true;
                }

                try
                {
                    using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods"))
                    using (ManagementObjectCollection col = s.Get())
                    {
                        foreach (ManagementBaseObject item in col)
                        {
                            using (ManagementObject mo = item as ManagementObject)
                            {
                                if (mo == null) continue;
                                string inst = Convert.ToString(mo["InstanceName"]);
                                if (string.IsNullOrEmpty(inst)) continue;
                                string key = Bright.HardwareId(inst);
                                bool match = key.Length > 0 && key.Equals(Bright.HardwareId(m.InstancePath), StringComparison.OrdinalIgnoreCase);
                                if (!match && !forceFirst) continue;
                                using (ManagementBaseObject inParams = mo.GetMethodParameters("WmiSetBrightness"))
                                {
                                    inParams["Timeout"] = (uint)int.MaxValue;
                                    inParams["Brightness"] = (byte)Math.Max(0, Math.Min(100, percent));
                                    mo.InvokeMethod("WmiSetBrightness", inParams, null);
                                    lastWmiWriteTick = System.Diagnostics.Stopwatch.GetTimestamp();
                                }
                                return true;
                            }
                        }
                    }
                }
                catch { }
            }
            return false;
        }

        private static IntPtr OpenDisplayDc(string deviceName)
        {
            IntPtr hdc = Native.CreateDC(null, deviceName, null, IntPtr.Zero);
            if (hdc == IntPtr.Zero) hdc = Native.CreateDC("DISPLAY", deviceName, null, IntPtr.Zero);
            return hdc;
        }

        public bool GetGammaRamp(string deviceName, ushort[] ramp)
        {
            if (!Platform.IsWindows || string.IsNullOrEmpty(deviceName) || ramp == null || ramp.Length != 768) return false;
            IntPtr hdc = IntPtr.Zero;
            try
            {
                hdc = OpenDisplayDc(deviceName);
                if (hdc == IntPtr.Zero) return false;
                return Native.GetDeviceGammaRamp(hdc, ramp);
            }
            catch { return false; }
            finally { if (hdc != IntPtr.Zero) Native.DeleteDC(hdc); }
        }

        public bool SetGammaRamp(string deviceName, ushort[] ramp)
        {
            if (!Platform.IsWindows || string.IsNullOrEmpty(deviceName) || ramp == null || ramp.Length != 768) return false;
            IntPtr hdc = IntPtr.Zero;
            try
            {
                hdc = OpenDisplayDc(deviceName);
                if (hdc == IntPtr.Zero) return false;
                return Native.SetDeviceGammaRamp(hdc, ramp);
            }
            catch { return false; }
            finally { if (hdc != IntPtr.Zero) Native.DeleteDC(hdc); }
        }

        public bool ProbeGamma(string deviceName)
        {
            ushort[] cur = new ushort[768];
            if (!GetGammaRamp(deviceName, cur)) return false;
            return SetGammaRamp(deviceName, cur);
        }
    }

    // ---------------- WDA_EXCLUDEFROMCAPTURE 隐身黑幕 ----------------
    internal class BlackoutForm : Form
    {
        public BlackoutForm(Rectangle bounds)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            ForeColor = Color.Black;
            ShowInTaskbar = false;
            TopMost = true;
            Enabled = false;
            Bounds = bounds;
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED
                            | Native.WS_EX_TRANSPARENT
                            | Native.WS_EX_TOPMOST
                            | Native.WS_EX_TOOLWINDOW
                            | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        public bool ApplyDisplayAffinity()
        {
            if (!Platform.IsWindows) return false;
            try { return Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE); }
            catch { return false; }
        }

        public void ForceBounds(Rectangle r)
        {
            Bounds = r;
            if (Platform.IsWindows)
            {
                try
                {
                    Native.SetWindowPos(Handle, Native.HWND_TOPMOST, r.X, r.Y, r.Width, r.Height,
                        Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
                }
                catch { }
            }
        }
    }

    internal class Win32BlackoutController : IBlackoutController
    {
        private readonly object lockObj = new object();
        private readonly List<BlackoutForm> forms = new List<BlackoutForm>();
        private Control uiControl;
        private bool active;
        private bool excluded;

        public void AttachUiControl(Control control)
        {
            lock (lockObj) { uiControl = control; }
        }

        public bool Active
        {
            get { lock (lockObj) { return active; } }
        }

        public bool ExcludedFromCapture
        {
            get { lock (lockObj) { return excluded; } }
        }

        public int ScreenCount
        {
            get { lock (lockObj) { return forms.Count; } }
        }

        public bool Apply(List<Rectangle> boundsList)
        {
            if (boundsList == null || boundsList.Count == 0)
            {
                Hide();
                return false;
            }
            Control host;
            lock (lockObj) { host = uiControl; }
            if (host == null || host.IsDisposed) return false;

            if (host.InvokeRequired)
            {
                bool res = false;
                host.Invoke(new MethodInvoker(delegate { res = ApplyOnUi(boundsList); }));
                return res;
            }
            return ApplyOnUi(boundsList);
        }

        private bool ApplyOnUi(List<Rectangle> boundsList)
        {
            HideOnUi();
            bool allExcluded = true;
            foreach (Rectangle r in boundsList)
            {
                if (r.Width <= 0 || r.Height <= 0) continue;
                BlackoutForm f = new BlackoutForm(r);
                IntPtr h = f.Handle;
                if (h == IntPtr.Zero)
                {
                    f.Dispose();
                    allExcluded = false;
                    continue;
                }
                bool affOk = f.ApplyDisplayAffinity();
                if (!affOk) allExcluded = false;
                f.Show();
                f.ForceBounds(r);
                forms.Add(f);
            }
            lock (lockObj)
            {
                active = forms.Count > 0;
                excluded = active && allExcluded;
                return active;
            }
        }

        public void Hide()
        {
            Control host;
            lock (lockObj) { host = uiControl; }
            if (host != null && !host.IsDisposed && host.InvokeRequired)
            {
                try { host.Invoke(new MethodInvoker(delegate { HideOnUi(); })); }
                catch { }
                return;
            }
            HideOnUi();
        }

        private void HideOnUi()
        {
            foreach (BlackoutForm f in forms)
            {
                try { f.Close(); f.Dispose(); } catch { }
            }
            forms.Clear();
            lock (lockObj)
            {
                active = false;
                excluded = false;
            }
        }
    }

    // ---------------- 亮度控制编排 ----------------
    internal static class Bright
    {
        internal static IDisplayBackend Backend = new Win32DisplayBackend();
        internal static IBlackoutController Blackout = new Win32BlackoutController();
        internal static int DdcRetryDelayMs = 30;
        internal static int PowerOnDelayMs = 150;

        private static readonly object stateLock = new object();
        private static readonly HashSet<string> GammaApplied = new HashSet<string>();
        private static readonly Dictionary<string, ushort[]> GammaSaved = new Dictionary<string, ushort[]>();
        private static readonly Dictionary<string, uint> ContrastSaved = new Dictionary<string, uint>();

        internal static void ResetStateForTests()
        {
            lock (stateLock)
            {
                GammaApplied.Clear();
                GammaSaved.Clear();
                ContrastSaved.Clear();
            }
        }

        // 设备实例路径形如 MONITOR\AUO6DA8\{4d36...}\0001
        // WMI 实例名形如   DISPLAY\AUO6DA8\5&bdf25b6&0&UID256_0
        // 两者枚举器不同，但中间那段硬件 ID 一致，用它做匹配
        internal static string HardwareId(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string[] parts = path.Split('\\');
            return parts.Length >= 2 ? parts[1] : path;
        }

        internal static MonItem MatchMonitor(List<MonItem> list, string wmiInstance)
        {
            string key = HardwareId(wmiInstance);
            if (key.Length == 0) return null;
            foreach (MonItem m in list)
            {
                if (HardwareId(m.InstancePath).Equals(key, StringComparison.OrdinalIgnoreCase)) return m;
            }
            return null;
        }

        // 读取当前平均亮度百分比，无法读取时返回 -1
        public static int CurrentPercent(List<MonItem> mons)
        {
            if (mons == null) return -1;
            int sum = 0, cnt = 0;
            foreach (MonItem m in mons)
            {
                if (m.Ddc && m.Max > m.Min)
                {
                    sum += (int)Math.Round((m.Cur - m.Min) * 100.0 / (m.Max - m.Min));
                    cnt++;
                }
                else if (m.Wmi)
                {
                    sum += (int)m.Cur;
                    cnt++;
                }
            }
            return cnt == 0 ? -1 : sum / cnt;
        }

        // 单次枚举完成「读取当前亮度 -> 决定方向 -> 应用新亮度 -> 释放句柄」
        public static ApplyResult Toggle(Config cfg, bool lastIsDark)
        {
            return Toggle(cfg, lastIsDark, true);
        }

        public static ApplyResult Toggle(Config cfg, bool lastIsDark, bool trustHardwareReadback)
        {
            List<MonItem> mons = Backend.Enumerate();
            try
            {
                int cur = trustHardwareReadback ? CurrentPercent(mons) : -1;
                int mid = (cfg.Dim + cfg.Bright) / 2;
                bool goDark = cur < 0 ? !lastIsDark : (cur > mid);
                int target = goDark ? cfg.Dim : cfg.Bright;
                return ApplyEnumerated(mons, target, cfg);
            }
            finally
            {
                Backend.Release(mons);
            }
        }

        // 闭环校验：若 Windows ACPI/WMI 延迟提交把目标亮度覆盖回旧值，自动补写一次
        public static bool VerifyAndReapplyWmi(int targetPercent)
        {
            bool reapplied = false;
            List<MonItem> mons = Backend.Enumerate();
            try
            {
                foreach (MonItem m in mons)
                {
                    if (!m.Ddc && m.Wmi && Math.Abs((int)m.Cur - targetPercent) > 2)
                    {
                        if (Backend.SetWmiBrightness(m, targetPercent, m.WmiFallback))
                            reapplied = true;
                    }
                }
            }
            finally
            {
                Backend.Release(mons);
            }
            return reapplied;
        }

        public static ApplyResult SetAll(int percent, Config cfg)
        {
            int clamped = Math.Max(0, Math.Min(100, percent));
            List<MonItem> mons = Backend.Enumerate();
            try
            {
                return ApplyEnumerated(mons, clamped, cfg);
            }
            finally
            {
                Backend.Release(mons);
            }
        }

        internal static ApplyResult ApplyEnumerated(List<MonItem> mons, int percent, Config cfg)
        {
            ApplyResult res = new ApplyResult();
            res.TargetPercent = percent;
            res.IsDark = percent <= (cfg.Dim + cfg.Bright) / 2;
            res.TotalCount = mons.Count;

            string[] channels = new string[mons.Count];
            bool[] okFlags = new bool[mons.Count];

            if (mons.Count > 1)
            {
                using (CountdownEvent done = new CountdownEvent(mons.Count))
                {
                    for (int i = 0; i < mons.Count; i++)
                    {
                        int idx = i;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try
                            {
                                string ch;
                                okFlags[idx] = ApplyOneMonitor(mons[idx], percent, res.IsDark, cfg, out ch);
                                channels[idx] = ch;
                            }
                            catch (Exception ex)
                            {
                                okFlags[idx] = false;
                                channels[idx] = "fail";
                                mons[idx].Status = "异常: " + ex.Message;
                            }
                            finally
                            {
                                done.Signal();
                            }
                        });
                    }
                    done.Wait();
                }
            }
            else if (mons.Count == 1)
            {
                string ch;
                okFlags[0] = ApplyOneMonitor(mons[0], percent, res.IsDark, cfg, out ch);
                channels[0] = ch;
            }

            List<Rectangle> blackoutBounds = new List<Rectangle>();
            List<string> blackoutNames = new List<string>();

            for (int i = 0; i < mons.Count; i++)
            {
                MonItem m = mons[i];
                if (channels[i] == "ddc") res.DdcCount++;
                else if (channels[i] == "wmi") res.WmiCount++;
                else if (channels[i] == "gamma") res.GammaCount++;
                else
                {
                    res.FailedCount++;
                    res.FailedDeviceNames.Add(m.DeviceName);
                }

                if (res.IsDark)
                {
                    if (cfg.Blackout == "always")
                    {
                        if (m.Bounds.Width > 0 && m.Bounds.Height > 0)
                        {
                            blackoutBounds.Add(m.Bounds);
                            blackoutNames.Add(m.DeviceName);
                        }
                    }
                    else if (cfg.Blackout == "auto" && !okFlags[i])
                    {
                        if (m.Bounds.Width > 0 && m.Bounds.Height > 0)
                        {
                            blackoutBounds.Add(m.Bounds);
                            blackoutNames.Add(m.DeviceName);
                        }
                    }
                }
            }

            if (!res.IsDark || cfg.Blackout == "off")
            {
                Blackout.Hide();
            }
            else if (cfg.Blackout == "always" && blackoutBounds.Count == 0 && Platform.IsWindows)
            {
                try
                {
                    foreach (Screen sc in Screen.AllScreens)
                    {
                        blackoutBounds.Add(sc.Bounds);
                        blackoutNames.Add(sc.DeviceName);
                    }
                }
                catch { }
            }

            if (res.IsDark && cfg.Blackout != "off")
            {
                if (blackoutBounds.Count > 0)
                {
                    if (Blackout.Apply(blackoutBounds))
                    {
                        res.BlackoutActive = true;
                        res.BlackoutExcludedFromCapture = Blackout.ExcludedFromCapture;
                        res.BlackoutDevices.AddRange(blackoutNames);
                        for (int i = 0; i < mons.Count; i++)
                        {
                            if (!okFlags[i] && blackoutNames.Contains(mons[i].DeviceName))
                            {
                                mons[i].Status = res.BlackoutExcludedFromCapture
                                    ? "隐身黑幕（对截屏隐身）"
                                    : "纯黑遮罩（未启用截屏隐身）";
                            }
                            else if (cfg.Blackout == "always" && blackoutNames.Contains(mons[i].DeviceName))
                            {
                                mons[i].Status += " + " + (res.BlackoutExcludedFromCapture ? "隐身黑幕" : "纯黑遮罩");
                            }
                        }
                    }
                }
                else
                {
                    Blackout.Hide();
                }
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("共 " + res.TotalCount + " 台显示器，目标亮度 " + percent + "%");
            sb.Append("硬件控制 " + res.DdcCount + " 台 | WMI " + res.WmiCount + " 台 | 软件Gamma " + res.GammaCount + " 台");
            if (res.BlackoutActive) sb.Append(" | 黑幕 " + res.BlackoutDevices.Count + " 台");
            if (res.FailedCount > 0) sb.Append(" | 失败 " + res.FailedCount + " 台");
            sb.AppendLine();
            for (int i = 0; i < mons.Count; i++)
            {
                sb.AppendLine("  " + mons[i].DisplayName + " (" + mons[i].DeviceName + ")：" + mons[i].Status);
            }
            res.Summary = sb.ToString();
            return res;
        }

        private static bool ApplyOneMonitor(MonItem m, int percent, bool isDarkTarget, Config cfg, out string channel)
        {
            channel = "fail";
            bool ok = false;
            bool usedHw = false;
            List<string> extras = new List<string>();

            if (m.Ddc)
            {
                uint lastTarget = 0;
                uint lastMax = m.Max;
                for (int k = 0; k < m.Physical.Count; k++)
                {
                    IntPtr h = m.Physical[k];
                    uint[] range = (k < m.PhysicalRanges.Count) ? m.PhysicalRanges[k] : null;
                    uint mn = range != null ? range[0] : m.Min;
                    uint mx = range != null ? range[2] : m.Max;
                    if (mx <= mn) continue;
                    uint target = mn + (uint)Math.Round((mx - mn) * percent / 100.0);
                    lastTarget = target;
                    lastMax = mx;

                    if (cfg.DdcPowerOff && !isDarkTarget && percent >= cfg.Bright)
                    {
                        if (Backend.SetVcp(h, Native.VCP_POWER_MODE, 0x01) && PowerOnDelayMs > 0)
                            Thread.Sleep(PowerOnDelayMs);
                        extras.Add("电源开");
                    }

                    bool setOk = Backend.SetDdcBrightness(h, target);
                    if (!setOk)
                    {
                        if (DdcRetryDelayMs > 0) Thread.Sleep(DdcRetryDelayMs);
                        setOk = Backend.SetDdcBrightness(h, target);
                    }

                    if (setOk)
                    {
                        ok = true;
                        usedHw = true;
                        if (cfg.DdcContrast)
                        {
                            string cKey = m.DeviceName + "#" + k;
                            if (isDarkTarget)
                            {
                                bool needSave;
                                lock (stateLock) { needSave = !ContrastSaved.ContainsKey(cKey); }
                                if (needSave)
                                {
                                    uint curC, maxC;
                                    if (Backend.GetVcp(h, Native.VCP_CONTRAST, out curC, out maxC))
                                    {
                                        lock (stateLock) { ContrastSaved[cKey] = curC; }
                                    }
                                }
                                if (Backend.SetVcp(h, Native.VCP_CONTRAST, 0))
                                    extras.Add("对比度=0");
                            }
                            else
                            {
                                uint savedC = 0;
                                bool hasSaved;
                                lock (stateLock) { hasSaved = ContrastSaved.TryGetValue(cKey, out savedC); }
                                if (hasSaved)
                                {
                                    if (Backend.SetVcp(h, Native.VCP_CONTRAST, savedC))
                                    {
                                        lock (stateLock) { ContrastSaved.Remove(cKey); }
                                        extras.Add("对比度恢复=" + savedC);
                                    }
                                }
                            }
                        }
                        if (cfg.DdcPowerOff && isDarkTarget && percent <= cfg.Dim)
                        {
                            if (Backend.SetVcp(h, Native.VCP_POWER_MODE, 0x04))
                                extras.Add("电源关");
                        }
                    }
                }
                if (ok)
                {
                    channel = "ddc";
                    m.Status = "硬件 DDC/CI -> " + lastTarget + " / " + lastMax;
                    if (extras.Count > 0) m.Status += " (" + string.Join(", ", extras.ToArray()) + ")";
                }
            }

            if (!ok && m.Wmi)
            {
                if (Backend.SetWmiBrightness(m, percent, m.WmiFallback))
                {
                    ok = true;
                    usedHw = true;
                    channel = "wmi";
                    m.Status = "WMI -> " + percent + "%";
                }
            }

            if (!ok)
            {
                if (percent >= 100)
                {
                    if (ResetGammaInternal(m))
                    {
                        ok = true;
                        channel = "gamma";
                        m.Status = "软件 Gamma -> 恢复原始曲线";
                    }
                }
                else
                {
                    double scale = Math.Max(cfg.GammaMin, percent / 100.0);
                    if (SetGamma(m, scale))
                    {
                        ok = true;
                        channel = "gamma";
                        m.Status = "软件 Gamma -> " + scale.ToString("0.00", CultureInfo.InvariantCulture);
                    }
                }
            }

            if (!ok)
            {
                m.Status = "未能控制";
            }

            // 修复 Bug：仅在硬件通道确实写入成功时，才清理此前遗留的软件 Gamma
            if (usedHw && HasGammaApplied(m.DeviceName))
            {
                ResetGammaInternal(m);
            }

            return ok;
        }

        private static bool HasGammaApplied(string deviceName)
        {
            lock (stateLock) { return GammaApplied.Contains(deviceName); }
        }

        public static bool SetGamma(MonItem m, double scale)
        {
            if (scale >= 0.999)
                return ResetGammaInternal(m);

            ushort[] saved = null;
            bool needRead;
            lock (stateLock)
            {
                needRead = !GammaSaved.TryGetValue(m.DeviceName, out saved);
            }
            if (needRead)
            {
                ushort[] cur = new ushort[768];
                if (Backend.GetGammaRamp(m.DeviceName, cur))
                {
                    saved = cur;
                    lock (stateLock) { GammaSaved[m.DeviceName] = cur; }
                }
            }

            ushort[] ramp = new ushort[768];
            if (saved != null && saved.Length == 768)
            {
                for (int i = 0; i < 768; i++)
                {
                    int v = (int)Math.Round(saved[i] * scale);
                    if (v < 0) v = 0;
                    if (v > 65535) v = 65535;
                    ramp[i] = (ushort)v;
                }
            }
            else
            {
                for (int i = 0; i < 256; i++)
                {
                    int v = (int)Math.Round(i * 257 * scale);
                    if (v < 0) v = 0;
                    if (v > 65535) v = 65535;
                    ushort u = (ushort)v;
                    ramp[i] = u;
                    ramp[i + 256] = u;
                    ramp[i + 512] = u;
                }
            }

            bool ok = Backend.SetGammaRamp(m.DeviceName, ramp);
            if (ok)
            {
                lock (stateLock) { GammaApplied.Add(m.DeviceName); }
            }
            return ok;
        }

        private static bool ResetGammaInternal(MonItem m)
        {
            ushort[] saved = null;
            bool hasSaved;
            lock (stateLock)
            {
                hasSaved = GammaSaved.TryGetValue(m.DeviceName, out saved);
            }

            ushort[] target;
            if (hasSaved && saved != null && saved.Length == 768)
            {
                target = saved;
            }
            else
            {
                target = new ushort[768];
                for (int i = 0; i < 256; i++)
                {
                    ushort u = (ushort)(i * 257);
                    target[i] = u;
                    target[i + 256] = u;
                    target[i + 512] = u;
                }
            }

            bool ok = Backend.SetGammaRamp(m.DeviceName, target);
            if (ok)
            {
                lock (stateLock) { GammaApplied.Remove(m.DeviceName); }
            }
            return ok;
        }

        public static void ResetAllGamma()
        {
            List<string> devices;
            lock (stateLock) { devices = new List<string>(GammaApplied); }
            foreach (string dev in devices)
            {
                MonItem m = new MonItem();
                m.DeviceName = dev;
                ResetGammaInternal(m);
            }
        }

        public static void RestoreAllContrast()
        {
            int count;
            lock (stateLock) { count = ContrastSaved.Count; }
            if (count == 0) return;

            List<MonItem> mons = Backend.Enumerate();
            try
            {
                foreach (MonItem m in mons)
                {
                    for (int k = 0; k < m.Physical.Count; k++)
                    {
                        string key = m.DeviceName + "#" + k;
                        uint savedC = 0;
                        bool has;
                        lock (stateLock) { has = ContrastSaved.TryGetValue(key, out savedC); }
                        if (!has) continue;
                        if (Backend.SetVcp(m.Physical[k], Native.VCP_CONTRAST, savedC))
                        {
                            lock (stateLock) { ContrastSaved.Remove(key); }
                        }
                    }
                }
            }
            finally
            {
                Backend.Release(mons);
            }
        }

        public static string FormatTip(string hotKeyDisplay)
        {
            string tip = string.IsNullOrEmpty(hotKeyDisplay)
                ? "diode - 左键切换最暗/最亮"
                : "diode - 左键切换明暗，" + hotKeyDisplay;
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            return tip;
        }

        public static string BuildStatus(Config cfg, bool isDark, bool hotKeyOk, string hotKeyError, bool asJson)
        {
            HotKeySpec hk = HotKeySpec.Parse(cfg.HotKey);
            List<MonItem> mons = Backend.Enumerate();
            try
            {
                int cur = CurrentPercent(mons);
                if (asJson)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.Append("{");
                    sb.Append("\"version\":\"").Append(JsonUtil.Escape(AppInfo.Version)).Append("\",");
                    sb.Append("\"isDark\":").Append(isDark ? "true" : "false").Append(",");
                    sb.Append("\"currentPercent\":").Append(cur.ToString(CultureInfo.InvariantCulture)).Append(",");
                    sb.Append("\"hotKey\":\"").Append(JsonUtil.Escape(hk.DisplayText)).Append("\",");
                    sb.Append("\"hotKeyRegistered\":").Append(hotKeyOk ? "true" : "false").Append(",");
                    sb.Append("\"hotKeyError\":\"").Append(JsonUtil.Escape(hotKeyError)).Append("\",");
                    sb.Append("\"configPath\":\"").Append(JsonUtil.Escape(Config.ActiveFilePath)).Append("\",");
                    sb.Append("\"blackoutMode\":\"").Append(JsonUtil.Escape(cfg.Blackout)).Append("\",");
                    sb.Append("\"blackoutActive\":").Append(Blackout.Active ? "true" : "false").Append(",");
                    sb.Append("\"blackoutExcludedFromCapture\":").Append(Blackout.ExcludedFromCapture ? "true" : "false").Append(",");
                    sb.Append("\"monitors\":[");
                    for (int i = 0; i < mons.Count; i++)
                    {
                        MonItem m = mons[i];
                        if (i > 0) sb.Append(",");
                        bool gammaOk = Backend.ProbeGamma(m.DeviceName);
                        sb.Append("{");
                        sb.Append("\"name\":\"").Append(JsonUtil.Escape(m.DisplayName)).Append("\",");
                        sb.Append("\"device\":\"").Append(JsonUtil.Escape(m.DeviceName)).Append("\",");
                        sb.Append("\"instancePath\":\"").Append(JsonUtil.Escape(m.InstancePath)).Append("\",");
                        sb.Append("\"ddc\":").Append(m.Ddc ? "true" : "false").Append(",");
                        sb.Append("\"wmi\":").Append(m.Wmi ? "true" : "false").Append(",");
                        sb.Append("\"gamma\":").Append(gammaOk ? "true" : "false").Append(",");
                        sb.Append("\"min\":").Append(m.Min.ToString(CultureInfo.InvariantCulture)).Append(",");
                        sb.Append("\"max\":").Append(m.Max.ToString(CultureInfo.InvariantCulture)).Append(",");
                        sb.Append("\"cur\":").Append(m.Cur.ToString(CultureInfo.InvariantCulture)).Append(",");
                        sb.Append("\"bounds\":{\"x\":").Append(m.Bounds.X)
                          .Append(",\"y\":").Append(m.Bounds.Y)
                          .Append(",\"w\":").Append(m.Bounds.Width)
                          .Append(",\"h\":").Append(m.Bounds.Height).Append("}");
                        sb.Append("}");
                    }
                    sb.Append("]}");
                    return sb.ToString();
                }
                else
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("diode v" + AppInfo.Version);
                    sb.AppendLine("状态    ：" + (isDark ? "暗" : "亮") + (cur >= 0 ? "（当前均值 " + cur + "%）" : "（无可读取硬件亮度）"));
                    sb.AppendLine("配置    ：" + Config.ActiveFilePath);
                    sb.AppendLine("热键    ：" + (hk.Enabled ? hk.DisplayText + (hotKeyOk ? "（已注册）" : "（未注册: " + hotKeyError + "）") : "已禁用"));
                    sb.AppendLine("隐身黑幕：" + cfg.Blackout + "（" + (Blackout.Active ? ("激活中, 截屏隐身=" + Blackout.ExcludedFromCapture) : "未激活") + "）");
                    sb.AppendLine("显示器  ：" + mons.Count + " 台");
                    for (int i = 0; i < mons.Count; i++)
                    {
                        MonItem m = mons[i];
                        bool gammaOk = Backend.ProbeGamma(m.DeviceName);
                        string ch = m.Ddc ? ("DDC/CI " + m.Cur + "/" + m.Max)
                                  : m.Wmi ? ("WMI " + m.Cur + "%")
                                  : gammaOk ? "Gamma" : "需黑幕兜底";
                        sb.AppendLine("  - " + m.DisplayName + " (" + m.DeviceName + ") [" + ch + "]");
                    }
                    return sb.ToString();
                }
            }
            finally
            {
                Backend.Release(mons);
            }
        }

        public static string Diagnostics(Config cfg, bool hotKeyOk, string hotKeyError)
        {
            HotKeySpec hk = HotKeySpec.Parse(cfg.HotKey);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("diode 诊断报告  v" + AppInfo.Version + "   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("程序版本：" + AppInfo.Version);
            sb.AppendLine("程序路径：" + Application.ExecutablePath);
            sb.AppendLine("配置文件：" + Config.ActiveFilePath);
            sb.AppendLine("运行平台：" + Environment.OSVersion.VersionString + (Platform.IsWindows ? "" : "（非 Windows）"));
            sb.AppendLine("热键    ：" + (hk.Enabled ? hk.DisplayText + (hotKeyOk ? "（已注册）" : "（未注册: " + hotKeyError + "）") : "已禁用"));
            sb.AppendLine("黑幕模式：" + cfg.Blackout + "    当前激活：" + (Blackout.Active ? ("是（截屏隐身=" + Blackout.ExcludedFromCapture + "）") : "否"));
            sb.AppendLine("DDC 扩展：对比度=" + cfg.DdcContrast + "    电源断电=" + cfg.DdcPowerOff + "    通知=" + cfg.Notify);

            float sc = Dpi.SystemScale();
            sb.AppendLine("DPI 感知：PerMonitorV2（由嵌入 manifest 声明）");
            int aw = -99;
            if (Platform.IsWindows)
            {
                try { aw = Native.GetAwarenessFromDpiAwarenessContext(Native.GetThreadDpiAwarenessContext()); } catch { }
            }
            string awDesc = aw == 2 ? "已生效 (PerMonitor)"
                          : aw == 1 ? "未生效！仅 System 感知"
                          : aw == 0 ? "未生效！Unaware"
                          : Platform.IsWindows ? ("未知(" + aw + ")") : "不适用（非 Windows）";
            sb.AppendLine("DPI 感知实测：" + awDesc + "    系统缩放：" + Math.Round(sc * 100) + "%    托盘图标尺寸：" + TrayIcon.PickSize() + "px");
            sb.AppendLine("");

            List<MonItem> mons = Backend.Enumerate();
            try
            {
                sb.AppendLine("检测到 " + mons.Count + " 台显示器：");
                foreach (MonItem m in mons)
                {
                    sb.AppendLine("----------------------------------------");
                    sb.AppendLine("名称      ：" + m.DisplayName);
                    sb.AppendLine("设备      ：" + m.DeviceName);
                    sb.AppendLine("坐标      ：" + m.Bounds.X + "," + m.Bounds.Y + "  " + m.Bounds.Width + "x" + m.Bounds.Height);
                    sb.AppendLine("设备 ID   ：" + m.InstancePath);
                    sb.AppendLine("物理句柄  ：" + m.Physical.Count + " 个" + (m.PhysicalDesc.Count > 0 ? " (" + string.Join(", ", m.PhysicalDesc.ToArray()) + ")" : ""));
                    sb.AppendLine("DDC/CI    ：" + (m.Ddc ? ("可用  当前 " + m.Cur + "  范围 " + m.Min + "~" + m.Max) : "不可用"));
                    if (m.Physical.Count > 0)
                    {
                        uint cv, cm, pv, pm;
                        bool hasC = Backend.GetVcp(m.Physical[0], Native.VCP_CONTRAST, out cv, out cm);
                        bool hasP = Backend.GetVcp(m.Physical[0], Native.VCP_POWER_MODE, out pv, out pm);
                        sb.AppendLine("VCP 0x12  ：" + (hasC ? ("对比度 " + cv + "/" + cm) : "不支持"));
                        sb.AppendLine("VCP 0xD6  ：" + (hasP ? ("电源模式 0x" + pv.ToString("X2")) : "不支持"));
                    }
                    sb.AppendLine("WMI       ：" + (m.Wmi ? ("可用" + (m.Ddc ? "" : "  当前 " + m.Cur)) : "不可用"));
                    sb.AppendLine("软件Gamma ：" + (Backend.ProbeGamma(m.DeviceName) ? "可用" : "不可用"));
                }
            }
            finally
            {
                Backend.Release(mons);
            }
            sb.AppendLine("----------------------------------------");
            sb.AppendLine("说明：优先 DDC/CI -> WMI -> 软件 Gamma；均不可用且开启黑幕时使用 WDA_EXCLUDEFROMCAPTURE 隐身黑幕兜底。");
            return sb.ToString();
        }
    }

    // ---------------- 配置（支持只读目录自动回退 AppData 与热重载） ----------------
    internal class Config
    {
        public int Dim = 0;
        public int Bright = 100;
        public string HotKey = "B";
        public double GammaMin = 0.10;
        public string Blackout = "auto";      // off | auto | always
        public bool DdcContrast = false;
        public bool DdcPowerOff = false;
        public string Notify = "error";       // off | error | all

        private static readonly object pathLock = new object();
        private static string activePath = null;

        public static string ActiveFilePath
        {
            get
            {
                lock (pathLock)
                {
                    if (activePath == null)
                    {
                        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                        activePath = ResolveFilePath(AppDomain.CurrentDomain.BaseDirectory, appData);
                    }
                    return activePath;
                }
            }
        }

        internal static void ResetResolvedPathForTests()
        {
            lock (pathLock) { activePath = null; }
        }

        internal static string ResolveFilePath(string exeDir, string appDataDir)
        {
            string localPath = Path.Combine(exeDir, "config.ini");
            if (IsFileLocationWritable(exeDir, localPath))
                return localPath;

            if (string.IsNullOrEmpty(appDataDir))
                return localPath;

            string fallbackDir = Path.Combine(appDataDir, "diode");
            try { Directory.CreateDirectory(fallbackDir); } catch { }
            return Path.Combine(fallbackDir, "config.ini");
        }

        private static bool IsFileLocationWritable(string dir, string targetFile)
        {
            try
            {
                if (File.Exists(targetFile))
                {
                    using (FileStream fs = new FileStream(targetFile, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                    {
                        return fs.CanWrite;
                    }
                }
                string probe = Path.Combine(dir, ".diode_wt_" + Guid.NewGuid().ToString("N"));
                using (FileStream fs = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.WriteByte(0);
                }
                try { File.Delete(probe); } catch { }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static DateTime LastWriteUtc(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return DateTime.MinValue;
                return File.GetLastWriteTimeUtc(path);
            }
            catch { return DateTime.MinValue; }
        }

        public static Config Load()
        {
            return LoadFrom(ActiveFilePath, true);
        }

        internal static Config LoadFrom(string path, bool createIfMissing)
        {
            Config c = new Config();
            try
            {
                if (!File.Exists(path))
                {
                    if (createIfMissing) c.SaveTo(path);
                }
                else
                {
                    foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string s = raw.Trim();
                        if (s.Length == 0 || s.StartsWith(";") || s.StartsWith("#")) continue;
                        int i = s.IndexOf('=');
                        if (i <= 0) continue;
                        string k = s.Substring(0, i).Trim().ToLowerInvariant();
                        string v = s.Substring(i + 1).Trim();
                        int iv;
                        double dv;
                        bool bv;
                        switch (k)
                        {
                            case "dim": if (int.TryParse(v, out iv)) c.Dim = iv; break;
                            case "bright": if (int.TryParse(v, out iv)) c.Bright = iv; break;
                            case "hotkey": c.HotKey = v; break;
                            case "gammamin": if (double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out dv)) c.GammaMin = dv; break;
                            case "blackout": c.Blackout = v; break;
                            case "ddccontrast": if (TryParseBool(v, out bv)) c.DdcContrast = bv; break;
                            case "ddcpoweroff": if (TryParseBool(v, out bv)) c.DdcPowerOff = bv; break;
                            case "notify": c.Notify = v; break;
                        }
                    }
                }
            }
            catch { }
            c.Normalize();
            return c;
        }

        public void Normalize()
        {
            Dim = Math.Max(0, Math.Min(100, Dim));
            Bright = Math.Max(0, Math.Min(100, Bright));
            GammaMin = Math.Max(0.02, Math.Min(1.0, GammaMin));
            if (HotKey == null) HotKey = "";

            string bm = Blackout == null ? "" : Blackout.Trim().ToLowerInvariant();
            if (bm == "off" || bm == "0" || bm == "false") Blackout = "off";
            else if (bm == "always" || bm == "on" || bm == "1" || bm == "true") Blackout = "always";
            else Blackout = "auto";

            string nf = Notify == null ? "" : Notify.Trim().ToLowerInvariant();
            if (nf == "off" || nf == "none" || nf == "0") Notify = "off";
            else if (nf == "all" || nf == "verbose") Notify = "all";
            else Notify = "error";
        }

        private static bool TryParseBool(string v, out bool result)
        {
            string s = v == null ? "" : v.Trim().ToLowerInvariant();
            if (s == "1" || s == "true" || s == "yes" || s == "on") { result = true; return true; }
            if (s == "0" || s == "false" || s == "no" || s == "off") { result = false; return true; }
            result = false;
            return false;
        }

        public void Save()
        {
            SaveTo(ActiveFilePath);
        }

        internal void SaveTo(string path)
        {
            try
            {
                Normalize();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("; diode 配置；修改后保存即自动生效（无需重启）");
                sb.AppendLine("; “最暗”亮度百分比（0~100）");
                sb.AppendLine("Dim=" + Dim);
                sb.AppendLine("; “最亮”亮度百分比（0~100）");
                sb.AppendLine("Bright=" + Bright);
                sb.AppendLine("; 全局热键：单键默认 Ctrl+Alt+<键>（如 B），或完整组合（如 Win+Shift+D）；留空禁用");
                sb.AppendLine("HotKey=" + HotKey);
                sb.AppendLine("; 硬件调光不可用时的软件 Gamma 最低系数（0.02~1.0，越小越暗）");
                sb.AppendLine("GammaMin=" + GammaMin.ToString("0.00", CultureInfo.InvariantCulture));
                sb.AppendLine("; 对截屏隐身的纯黑遮罩（WDA_EXCLUDEFROMCAPTURE）：off | auto | always");
                sb.AppendLine("Blackout=" + Blackout);
                sb.AppendLine("; DDC/CI 暗态联动对比度归零，亮态恢复原值（0/1）");
                sb.AppendLine("DdcContrast=" + (DdcContrast ? "1" : "0"));
                sb.AppendLine("; DDC/CI 暗态尝试 VCP 0xD6=0x04 真断背光（部分 DP 屏会重排窗口，默认 0）");
                sb.AppendLine("DdcPowerOff=" + (DdcPowerOff ? "1" : "0"));
                sb.AppendLine("; 托盘气泡通知策略：off | error | all（默认 error，避免熄屏时闪白）");
                sb.AppendLine("Notify=" + Notify);
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }

    // ---------------- 单实例 Named Pipe IPC ----------------
    internal class IpcResponse
    {
        public int ExitCode;
        public string Output = "";

        public IpcResponse(int exitCode, string output)
        {
            ExitCode = exitCode;
            Output = output == null ? "" : output;
        }
    }

    internal static class Ipc
    {
        public static string SanitizeName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "default";
            StringBuilder sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                    sb.Append(c);
                else
                    sb.Append('_');
            }
            return sb.ToString();
        }

        public static string DefaultPipeName()
        {
            return "diode_ipc_" + SanitizeName(Environment.UserName);
        }
    }

    internal delegate IpcResponse IpcHandler(string command);

    internal class IpcServer : IDisposable
    {
        private readonly string pipeName;
        private readonly IpcHandler handler;
        private Thread thread;
        private volatile bool stopping;

        public IpcServer(string pipeName, IpcHandler handler)
        {
            this.pipeName = pipeName;
            this.handler = handler;
            thread = new Thread(ListenLoop);
            thread.IsBackground = true;
            thread.Name = "diode-ipc";
            thread.Start();
        }

        private void ListenLoop()
        {
            UTF8Encoding utf8 = new UTF8Encoding(false);
            NamedPipeServerStream server = null;
            try
            {
                while (!stopping)
                {
                    try
                    {
                        if (server == null)
                        {
                            server = new NamedPipeServerStream(
                                pipeName,
                                PipeDirection.InOut,
                                4,
                                PipeTransmissionMode.Byte,
                                PipeOptions.None);
                        }
                        server.WaitForConnection();
                        if (stopping) break;

                        string cmd = IpcClient.ReadLineUtf8(server, 4096);
                        if (cmd != null)
                        {
                            IpcResponse resp = handler(cmd.Trim());
                            if (resp == null) resp = new IpcResponse(1, "empty response");
                            byte[] body = utf8.GetBytes(resp.Output == null ? "" : resp.Output);
                            byte[] header = utf8.GetBytes(
                                resp.ExitCode.ToString(CultureInfo.InvariantCulture) + " " +
                                body.Length.ToString(CultureInfo.InvariantCulture) + "\n");
                            server.Write(header, 0, header.Length);
                            if (body.Length > 0) server.Write(body, 0, body.Length);
                            server.Flush();
                            try { server.WaitForPipeDrain(); } catch { }
                        }
                        if (!stopping)
                        {
                            try { server.Disconnect(); }
                            catch
                            {
                                try { server.Dispose(); } catch { }
                                server = null;
                            }
                        }
                    }
                    catch
                    {
                        if (server != null)
                        {
                            try { server.Dispose(); } catch { }
                            server = null;
                        }
                        if (!stopping) Thread.Sleep(25);
                    }
                }
            }
            finally
            {
                if (server != null)
                {
                    try { server.Dispose(); } catch { }
                }
            }
        }

        public void Dispose()
        {
            if (stopping) return;
            stopping = true;
            try
            {
                using (NamedPipeClientStream wake = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut))
                {
                    wake.Connect(80);
                }
            }
            catch { }
            if (thread != null && thread.IsAlive)
            {
                try { thread.Join(500); } catch { }
            }
        }
    }

    internal static class IpcClient
    {
        internal static string ReadLineUtf8(Stream s, int maxBytes)
        {
            List<byte> bytes = new List<byte>();
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0)
                {
                    if (bytes.Count == 0) return null;
                    break;
                }
                if (b == '\n') break;
                if (bytes.Count >= maxBytes)
                    throw new IOException("ipc line too long");
                bytes.Add((byte)b);
            }
            int len = bytes.Count;
            if (len > 0 && bytes[len - 1] == '\r') len--;
            if (len == 0) return "";
            return new UTF8Encoding(false).GetString(bytes.ToArray(), 0, len);
        }

        internal static byte[] ReadExact(Stream s, int count)
        {
            if (count == 0) return new byte[0];
            byte[] buf = new byte[count];
            int off = 0;
            while (off < count)
            {
                int n = s.Read(buf, off, count - off);
                if (n <= 0) return null;
                off += n;
            }
            return buf;
        }

        public static bool TrySend(string pipeName, string command, int timeoutMs, out int exitCode, out string output)
        {
            exitCode = 1;
            output = "";
            UTF8Encoding utf8 = new UTF8Encoding(false);
            int attempts = 3;
            for (int a = 0; a < attempts; a++)
            {
                try
                {
                    using (NamedPipeClientStream client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut))
                    {
                        client.Connect(timeoutMs);
                        string req = (command == null ? "" : command).Replace('\r', ' ').Replace('\n', ' ') + "\n";
                        byte[] reqBytes = utf8.GetBytes(req);
                        client.Write(reqBytes, 0, reqBytes.Length);
                        client.Flush();

                        string header = ReadLineUtf8(client, 1024);
                        if (header == null)
                            throw new IOException("empty ipc response header");

                        string[] parts = header.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        int parsedCode;
                        int bodyLen;
                        if (parts.Length != 2 ||
                            !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedCode) ||
                            !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out bodyLen) ||
                            bodyLen < 0 || bodyLen > 4 * 1024 * 1024)
                        {
                            return false;
                        }

                        byte[] bodyBytes = ReadExact(client, bodyLen);
                        if (bodyBytes == null)
                            throw new IOException("truncated ipc response body");

                        exitCode = parsedCode;
                        output = bodyLen == 0 ? "" : utf8.GetString(bodyBytes);
                        return true;
                    }
                }
                catch (TimeoutException)
                {
                    return false;
                }
                catch (IOException)
                {
                    if (a + 1 < attempts) { Thread.Sleep(25); continue; }
                    return false;
                }
                catch
                {
                    return false;
                }
            }
            return false;
        }
    }

    // ---------------- 隐藏窗体（承载全局热键） ----------------
    internal class HiddenForm : Form
    {
        public event EventHandler HotKeyPressed;
        public event EventHandler EmergencyHotKeyPressed;
        public event EventHandler DisplayChanged;

        public HiddenForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-5000, -5000);
            Size = new Size(1, 1);
        }

        protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == 1 && HotKeyPressed != null) HotKeyPressed(this, EventArgs.Empty);
                else if (id == 2 && EmergencyHotKeyPressed != null) EmergencyHotKeyPressed(this, EventArgs.Empty);
            }
            if (m.Msg == Native.WM_DISPLAYCHANGE && DisplayChanged != null)
                DisplayChanged(this, EventArgs.Empty);
            base.WndProc(ref m);
        }
    }

    // ---------------- 托盘应用 ----------------
    internal class TrayApp : ApplicationContext
    {
        private NotifyIcon ni;
        private HiddenForm form;
        private Config cfg;
        private DateTime cfgWriteUtc = DateTime.MinValue;
        private FileSystemWatcher cfgWatcher;
        private System.Windows.Forms.Timer cfgDebounce;
        private IpcServer ipcServer;

        private ToolStripMenuItem miDim;
        private ToolStripMenuItem miBright;
        private ToolStripMenuItem miBlackoutAuto;
        private ToolStripMenuItem miBlackoutAlways;
        private ToolStripMenuItem miBlackoutOff;

        private bool isDark = false;
        private bool hasApplied = false;
        private long lastActionTick = 0;
        private bool busy = false;
        private bool hasPending = false;
        private string pendingMode = null;
        private int pendingPercent = 0;
        private int actionSeq = 0;
        private volatile bool exiting = false;
        private const long HardwareSettleMs = 1500;
        private bool hotKeyOk = false;
        private string hotKeyError = "";
        private bool emergencyHotKeyRegistered = false;
        private string lastHotKeyWarn = "";
        private Font menuFont = null;
        private readonly object sync = new object();
        private readonly object cfgLock = new object();

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "diode";
        private const int HotKeyIdMain = 1;
        private const int HotKeyIdEmergency = 2;

        public TrayApp()
        {
            cfg = Config.Load();
            cfgWriteUtc = Config.LastWriteUtc(Config.ActiveFilePath);

            form = new HiddenForm();
            form.HotKeyPressed += delegate { Toggle(); };
            form.EmergencyHotKeyPressed += delegate { EmergencyWake(); };
            form.DisplayChanged += delegate { RefreshTip(); RefreshIcon(); };
            IntPtr dummy = form.Handle; // 强制创建句柄
            if (dummy == IntPtr.Zero) throw new InvalidOperationException("Failed to create message window handle.");

            Win32BlackoutController winBlackout = Bright.Blackout as Win32BlackoutController;
            if (winBlackout != null) winBlackout.AttachUiControl(form);

            ni = new NotifyIcon();
            ni.Icon = TrayIcon.Create(false);
            ni.ContextMenuStrip = BuildMenu();
            ni.Visible = true;
            // 同时监听 MouseClick 和 MouseDoubleClick（在 NotifyIcon 中两者互斥），
            // 防止 500ms 双击窗口内的第二次点击被吞掉
            ni.MouseClick += OnIconClick;
            ni.MouseDoubleClick += OnIconClick;

            RegisterHot(true);
            RefreshTip();
            SetupConfigWatcher();

            SystemEvents.SessionEnding += OnSessionEnding;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            ipcServer = new IpcServer(Ipc.DefaultPipeName(), HandleIpcCommand);
            SyncInitialBrightnessAsync();
        }

        private ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            miDim = new ToolStripMenuItem("调到最暗 (" + cfg.Dim + "%)", null, delegate { Apply(GetConfig().Dim); });
            miBright = new ToolStripMenuItem("调到最亮 (" + cfg.Bright + "%)", null, delegate { Apply(GetConfig().Bright); });
            menu.Items.Add(miDim);
            menu.Items.Add(miBright);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miBlackout = new ToolStripMenuItem("隐身黑幕");
            miBlackoutAuto = new ToolStripMenuItem("自动（兜底）", null, delegate { SetBlackoutMode("auto"); });
            miBlackoutAlways = new ToolStripMenuItem("始终启用", null, delegate { SetBlackoutMode("always"); });
            miBlackoutOff = new ToolStripMenuItem("关闭", null, delegate { SetBlackoutMode("off"); });
            miBlackout.DropDownItems.Add(miBlackoutAuto);
            miBlackout.DropDownItems.Add(miBlackoutAlways);
            miBlackout.DropDownItems.Add(miBlackoutOff);
            menu.Items.Add(miBlackout);

            ToolStripMenuItem miRun = new ToolStripMenuItem("开机自动启动");
            miRun.Checked = IsAutoStart();
            miRun.Click += delegate { SetAutoStart(!IsAutoStart()); miRun.Checked = IsAutoStart(); };
            menu.Items.Add(miRun);

            menu.Items.Add("编辑配置文件", null, delegate
            {
                try { System.Diagnostics.Process.Start("notepad.exe", Config.ActiveFilePath); }
                catch { }
            });
            menu.Items.Add("诊断信息", null, delegate { ShowDiag(); });
            menu.Items.Add(new ToolStripSeparator());
            ToolStripItem miVer = menu.Items.Add("diode v" + AppInfo.Version);
            miVer.Enabled = false;
            menu.Items.Add("退出", null, delegate { Exit(); });
            menu.ShowImageMargin = false;
            menu.Opening += OnMenuOpening;
            UpdateMenuLabels();
            return menu;
        }

        private Config GetConfig()
        {
            lock (cfgLock) { return cfg; }
        }

        private void UpdateMenuLabels()
        {
            Config c = GetConfig();
            if (miDim != null) miDim.Text = "调到最暗 (" + c.Dim + "%)";
            if (miBright != null) miBright.Text = "调到最亮 (" + c.Bright + "%)";
            if (miBlackoutAuto != null) miBlackoutAuto.Checked = (c.Blackout == "auto");
            if (miBlackoutAlways != null) miBlackoutAlways.Checked = (c.Blackout == "always");
            if (miBlackoutOff != null) miBlackoutOff.Checked = (c.Blackout == "off");
        }

        private void SetBlackoutMode(string mode)
        {
            lock (cfgLock)
            {
                cfg.Blackout = mode;
                cfg.Save();
                cfgWriteUtc = Config.LastWriteUtc(Config.ActiveFilePath);
            }
            UpdateMenuLabels();
            if (mode == "off")
            {
                Bright.Blackout.Hide();
                UpdateEmergencyHotKey();
            }
        }

        private void SetupConfigWatcher()
        {
            try
            {
                string path = Config.ActiveFilePath;
                string dir = Path.GetDirectoryName(path);
                string file = Path.GetFileName(path);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

                cfgDebounce = new System.Windows.Forms.Timer();
                cfgDebounce.Interval = 200;
                cfgDebounce.Tick += delegate
                {
                    cfgDebounce.Stop();
                    ReloadConfigIfChanged(true);
                };

                cfgWatcher = new FileSystemWatcher(dir, file);
                cfgWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
                FileSystemEventHandler trigger = delegate
                {
                    try
                    {
                        if (form != null && !form.IsDisposed && form.IsHandleCreated)
                        {
                            form.BeginInvoke(new MethodInvoker(delegate
                            {
                                if (cfgDebounce != null)
                                {
                                    cfgDebounce.Stop();
                                    cfgDebounce.Start();
                                }
                            }));
                        }
                    }
                    catch { }
                };
                cfgWatcher.Changed += trigger;
                cfgWatcher.Created += trigger;
                cfgWatcher.Renamed += delegate { trigger(null, null); };
                cfgWatcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        private void ReloadConfigIfChanged(bool onUiThread)
        {
            bool changed = false;
            string oldHotKey = "";
            string newHotKey = "";
            DateTime latest = Config.LastWriteUtc(Config.ActiveFilePath);
            lock (cfgLock)
            {
                if (latest != DateTime.MinValue && latest != cfgWriteUtc)
                {
                    oldHotKey = cfg.HotKey;
                    cfg = Config.Load();
                    newHotKey = cfg.HotKey;
                    cfgWriteUtc = latest;
                    changed = true;
                }
            }
            if (!changed) return;

            MethodInvoker applyUi = delegate
            {
                UpdateMenuLabels();
                if (!string.Equals(oldHotKey, newHotKey, StringComparison.OrdinalIgnoreCase))
                    RegisterHot(true);
                RefreshTip();
                UpdateEmergencyHotKey();
            };

            if (onUiThread || form == null || !form.InvokeRequired)
                applyUi();
            else
            {
                try { form.BeginInvoke(applyUi); } catch { }
            }
        }

        private void SyncInitialBrightnessAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<MonItem> mons = Bright.Backend.Enumerate();
                    int cur;
                    try { cur = Bright.CurrentPercent(mons); }
                    finally { Bright.Backend.Release(mons); }
                    if (cur >= 0)
                    {
                        Config c = GetConfig();
                        bool dark = cur <= (c.Dim + c.Bright) / 2;
                        bool updated = false;
                        lock (sync)
                        {
                            if (!hasApplied)
                            {
                                isDark = dark;
                                updated = true;
                            }
                        }
                        if (updated && form != null && !form.IsDisposed)
                        {
                            form.BeginInvoke(new MethodInvoker(delegate { SetIcon(dark); }));
                        }
                    }
                }
                catch { }
            });
        }

        // WinForms 的 ContextMenuStrip 不会自己跟随屏幕 DPI 变化，
        // 每次弹出前按当前所在屏的缩放比重算字体与图像尺寸。
        private void OnMenuOpening(object sender, CancelEventArgs e)
        {
            ReloadConfigIfChanged(true);
            UpdateMenuLabels();

            ContextMenuStrip menu = sender as ContextMenuStrip;
            if (menu == null) return;
            try
            {
                float scale = Dpi.ScaleAtCursor();
                float sysScale = Dpi.SystemScale();
                Font mf = SystemFonts.MenuFont;
                float basePt = sysScale > 0.01f ? mf.SizeInPoints / sysScale : mf.SizeInPoints;
                Font want = new Font(mf.FontFamily, basePt * scale, mf.Style, GraphicsUnit.Point);

                if (menu.Font == null || Math.Abs(menu.Font.Size - want.Size) > 0.01f)
                {
                    Font prev = menuFont;
                    menuFont = want;
                    menu.Font = want;
                    if (prev != null) { try { prev.Dispose(); } catch { } }
                }
                else { want.Dispose(); }

                int px = (int)Math.Round(16f * scale);
                if (px < 16) px = 16;
                if (menu.ImageScalingSize.Width != px) menu.ImageScalingSize = new Size(px, px);
            }
            catch { }
        }

        private void RegisterHot(bool notifyOnFailure)
        {
            Config c = GetConfig();
            try
            {
                if (Platform.IsWindows) Native.UnregisterHotKey(form.Handle, HotKeyIdMain);
            }
            catch { }

            HotKeySpec spec = HotKeySpec.Parse(c.HotKey);
            if (!spec.Enabled)
            {
                hotKeyOk = false;
                hotKeyError = spec.Error;
                if (notifyOnFailure && !string.IsNullOrEmpty(spec.Error) && c.Notify != "off" && lastHotKeyWarn != spec.Error)
                {
                    lastHotKeyWarn = spec.Error;
                    ni.ShowBalloonTip(3500, "diode 热键无效", spec.Error, ToolTipIcon.Warning);
                }
                return;
            }

            if (!Platform.IsWindows)
            {
                hotKeyOk = false;
                hotKeyError = "非 Windows 环境";
                return;
            }

            try
            {
                bool ok = Native.RegisterHotKey(form.Handle, HotKeyIdMain, spec.Modifiers | Native.MOD_NOREPEAT, spec.VirtualKey);
                hotKeyOk = ok;
                if (ok)
                {
                    hotKeyError = "";
                    lastHotKeyWarn = "";
                }
                else
                {
                    int err = Marshal.GetLastWin32Error();
                    hotKeyError = "注册失败 (Win32=" + err + "，可能被其他程序占用)";
                    if (notifyOnFailure && c.Notify != "off" && lastHotKeyWarn != hotKeyError)
                    {
                        lastHotKeyWarn = hotKeyError;
                        ni.ShowBalloonTip(4000, "diode 热键冲突", spec.DisplayText + " " + hotKeyError, ToolTipIcon.Warning);
                    }
                }
            }
            catch (Exception ex)
            {
                hotKeyOk = false;
                hotKeyError = ex.Message;
            }
        }

        // 安全阀：当隐身黑幕激活但主热键未注册时，临时注册 Ctrl+Alt+B 防止无法唤醒
        private void UpdateEmergencyHotKey()
        {
            if (!Platform.IsWindows || form == null || form.IsDisposed) return;
            bool need = Bright.Blackout.Active && !hotKeyOk;
            if (need && !emergencyHotKeyRegistered)
            {
                try
                {
                    emergencyHotKeyRegistered = Native.RegisterHotKey(
                        form.Handle, HotKeyIdEmergency,
                        Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, (uint)'B');
                }
                catch { }
            }
            else if (!need && emergencyHotKeyRegistered)
            {
                try { Native.UnregisterHotKey(form.Handle, HotKeyIdEmergency); } catch { }
                emergencyHotKeyRegistered = false;
            }
        }

        private void EmergencyWake()
        {
            Config c = GetConfig();
            Apply(c.Bright);
        }

        private void OnIconClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Toggle();
        }

        private bool ShouldTrustHardwareReadback()
        {
            if (!hasApplied) return true;
            long freq = System.Diagnostics.Stopwatch.Frequency;
            if (freq <= 0) return false;
            long elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - lastActionTick) * 1000L / freq;
            return elapsedMs < 0 || elapsedMs >= HardwareSettleMs;
        }

        private void Toggle()
        {
            EnqueueInteractive("toggle", 0);
        }

        private void Apply(int percent)
        {
            EnqueueInteractive("set", percent);
        }

        private void EnqueueInteractive(string mode, int percent)
        {
            lock (sync)
            {
                actionSeq++;
                if (busy)
                {
                    hasPending = true;
                    pendingMode = mode;
                    pendingPercent = percent;
                    return;
                }
                busy = true;
            }
            ThreadPool.QueueUserWorkItem(delegate { RunActionLoop(mode, percent); });
        }

        private void RunActionLoop(string initialMode, int initialPercent)
        {
            string curMode = initialMode;
            int curPercent = initialPercent;
            try
            {
                while (true)
                {
                    RunSingleAction(curMode, curPercent);
                    lock (sync)
                    {
                        if (!hasPending)
                        {
                            busy = false;
                            Monitor.PulseAll(sync);
                            return;
                        }
                        curMode = pendingMode;
                        curPercent = pendingPercent;
                        hasPending = false;
                    }
                }
            }
            finally
            {
                lock (sync)
                {
                    if (busy)
                    {
                        busy = false;
                        Monitor.PulseAll(sync);
                    }
                }
            }
        }

        private IpcResponse ExecuteAction(string mode, int percent)
        {
            long deadlineFreq = System.Diagnostics.Stopwatch.Frequency;
            long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
            lock (sync)
            {
                while (busy)
                {
                    long elapsedMs = deadlineFreq > 0
                        ? (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * 1000L / deadlineFreq
                        : 2000;
                    int remain = (int)(2000 - elapsedMs);
                    if (remain <= 0) return new IpcResponse(0, "busy");
                    Monitor.Wait(sync, remain);
                }
                busy = true;
            }
            try
            {
                return RunSingleAction(mode, percent);
            }
            finally
            {
                string nextMode = null;
                int nextPercent = 0;
                bool startNext = false;
                lock (sync)
                {
                    if (hasPending)
                    {
                        nextMode = pendingMode;
                        nextPercent = pendingPercent;
                        hasPending = false;
                        startNext = true;
                    }
                    else
                    {
                        busy = false;
                        Monitor.PulseAll(sync);
                    }
                }
                if (startNext)
                {
                    ThreadPool.QueueUserWorkItem(delegate { RunActionLoop(nextMode, nextPercent); });
                }
            }
        }

        private IpcResponse RunSingleAction(string mode, int percent)
        {
            try
            {
                ReloadConfigIfChanged(false);
                Config c = GetConfig();
                bool prevDark;
                bool trustHw;
                int mySeq;
                lock (sync)
                {
                    mySeq = ++actionSeq;
                    prevDark = isDark;
                    trustHw = ShouldTrustHardwareReadback();
                }

                ApplyResult res;
                if (mode == "toggle")
                    res = Bright.Toggle(c, prevDark, trustHw);
                else
                    res = Bright.SetAll(percent, c);

                lock (sync)
                {
                    isDark = res.IsDark;
                    hasApplied = true;
                    lastActionTick = System.Diagnostics.Stopwatch.GetTimestamp();
                }

                if (res.WmiCount > 0)
                {
                    int targetPct = res.TargetPercent;
                    ThreadPool.QueueUserWorkItem(delegate { VerifyWmiSettled(mySeq, targetPct); });
                }

                if (form != null && !form.IsDisposed)
                {
                    form.BeginInvoke(new MethodInvoker(delegate
                    {
                        SetIcon(res.IsDark);
                        RefreshTip();
                        UpdateEmergencyHotKey();
                        if (c.Notify == "all")
                        {
                            ni.ShowBalloonTip(2200, res.IsDark ? "已调至最暗" : "已调至最亮", res.Summary, ToolTipIcon.Info);
                        }
                        else if (c.Notify == "error" && res.FailedCount > 0 && !res.BlackoutActive)
                        {
                            ni.ShowBalloonTip(3500, "diode 部分显示器失败", res.Summary, ToolTipIcon.Warning);
                        }
                    }));
                }
                return new IpcResponse(0, res.Summary);
            }
            catch (Exception ex)
            {
                Config c = GetConfig();
                if (c.Notify != "off" && form != null && !form.IsDisposed)
                {
                    try
                    {
                        form.BeginInvoke(new MethodInvoker(delegate
                        {
                            ni.ShowBalloonTip(4000, "diode 出错", ex.Message, ToolTipIcon.Error);
                        }));
                    }
                    catch { }
                }
                return new IpcResponse(1, ex.Message + Environment.NewLine);
            }
        }

        private IpcResponse HandleIpcCommand(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return new IpcResponse(2, "empty command\n");
            string[] parts = raw.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return new IpcResponse(2, "empty command\n");
            string cmd = parts[0].ToLowerInvariant();

            ReloadConfigIfChanged(false);
            Config c = GetConfig();

            if (cmd == "dim") return ExecuteAction("set", c.Dim);
            if (cmd == "bright") return ExecuteAction("set", c.Bright);
            if (cmd == "toggle") return ExecuteAction("toggle", 0);
            if (cmd == "set" && parts.Length >= 2)
            {
                int p;
                if (!int.TryParse(parts[1], out p)) return new IpcResponse(2, "invalid brightness\n");
                return ExecuteAction("set", p);
            }
            if (cmd == "blackout" && parts.Length >= 2)
            {
                string sub = parts[1].ToLowerInvariant();
                bool turnOn;
                if (sub == "on") turnOn = true;
                else if (sub == "off") turnOn = false;
                else if (sub == "toggle") turnOn = !Bright.Blackout.Active;
                else return new IpcResponse(2, "usage: blackout on|off|toggle\n");

                if (!turnOn)
                {
                    Bright.Blackout.Hide();
                    if (form != null && !form.IsDisposed)
                        form.BeginInvoke(new MethodInvoker(delegate { UpdateEmergencyHotKey(); }));
                    return new IpcResponse(0, "blackout: off\n");
                }

                List<Rectangle> bounds = new List<Rectangle>();
                List<MonItem> mons = Bright.Backend.Enumerate();
                try
                {
                    foreach (MonItem m in mons)
                    {
                        if (m.Bounds.Width > 0 && m.Bounds.Height > 0) bounds.Add(m.Bounds);
                    }
                }
                finally { Bright.Backend.Release(mons); }
                if (bounds.Count == 0 && Platform.IsWindows)
                {
                    foreach (Screen sc in Screen.AllScreens) bounds.Add(sc.Bounds);
                }
                bool ok = Bright.Blackout.Apply(bounds);
                if (form != null && !form.IsDisposed)
                    form.BeginInvoke(new MethodInvoker(delegate { UpdateEmergencyHotKey(); }));
                if (!ok) return new IpcResponse(1, "blackout: failed to activate\n");
                return new IpcResponse(0, "blackout: on (excludedFromCapture=" + Bright.Blackout.ExcludedFromCapture + ", screens=" + Bright.Blackout.ScreenCount + ")\n");
            }
            if (cmd == "status")
            {
                bool asJson = parts.Length >= 2 && parts[1].ToLowerInvariant() == "--json";
                bool dark;
                lock (sync) { dark = isDark; }
                return new IpcResponse(0, Bright.BuildStatus(c, dark, hotKeyOk, hotKeyError, asJson));
            }
            if (cmd == "diag")
            {
                return new IpcResponse(0, Bright.Diagnostics(c, hotKeyOk, hotKeyError));
            }
            return new IpcResponse(2, "unknown command: " + cmd + "\n");
        }

        private void VerifyWmiSettled(int seq, int targetPercent)
        {
            int[] delays = new int[] { 380, 420 };
            for (int i = 0; i < delays.Length; i++)
            {
                Thread.Sleep(delays[i]);
                lock (sync)
                {
                    if (exiting || actionSeq != seq || hasPending || busy) return;
                }
                bool reapplied = false;
                try { reapplied = Bright.VerifyAndReapplyWmi(targetPercent); }
                catch { return; }
                if (!reapplied) return;
                lock (sync)
                {
                    if (actionSeq == seq)
                        lastActionTick = System.Diagnostics.Stopwatch.GetTimestamp();
                }
            }
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            CleanupHardwareState();
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                lock (sync) { hasApplied = false; }
                RefreshIcon();
                RefreshTip();
                SyncInitialBrightnessAsync();
            }
        }

        private void CleanupHardwareState()
        {
            try { Bright.Blackout.Hide(); } catch { }
            try { Bright.ResetAllGamma(); } catch { }
            try { Bright.RestoreAllContrast(); } catch { }
        }

        private void RefreshIcon()
        {
            bool dark;
            lock (sync) { dark = isDark; }
            try { SetIcon(dark); } catch { }
        }

        private void SetIcon(bool dark)
        {
            try
            {
                Icon old = ni.Icon;
                ni.Icon = TrayIcon.Create(dark);
                if (old != null) old.Dispose();
            }
            catch { }
        }

        private void RefreshTip()
        {
            try
            {
                HotKeySpec spec = HotKeySpec.Parse(GetConfig().HotKey);
                ni.Text = Bright.FormatTip(spec.Enabled ? spec.DisplayText : "");
            }
            catch { }
        }

        private void ShowDiag()
        {
            try
            {
                string text = Bright.Diagnostics(GetConfig(), hotKeyOk, hotKeyError);
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "diode-诊断.txt");
                File.WriteAllText(path, text, new UTF8Encoding(true));
                System.Diagnostics.Process.Start("notepad.exe", path);
            }
            catch { }
        }

        private bool IsAutoStart()
        {
            if (!Platform.IsWindows) return false;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (k == null) return false;
                    object v = k.GetValue(RunValue);
                    if (v == null) return false;
                    string expected = "\"" + Application.ExecutablePath + "\"";
                    return string.Equals(Convert.ToString(v).Trim(), expected, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        private void SetAutoStart(bool on)
        {
            if (!Platform.IsWindows) return;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    if (on) k.SetValue(RunValue, "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue(RunValue, false);
                }
            }
            catch { }
        }

        private void Exit()
        {
            exiting = true;
            try { SystemEvents.SessionEnding -= OnSessionEnding; } catch { }
            try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
            if (ipcServer != null) { ipcServer.Dispose(); ipcServer = null; }
            if (cfgWatcher != null) { cfgWatcher.Dispose(); cfgWatcher = null; }
            if (cfgDebounce != null) { cfgDebounce.Dispose(); cfgDebounce = null; }
            if (Platform.IsWindows && form != null && !form.IsDisposed)
            {
                try { Native.UnregisterHotKey(form.Handle, HotKeyIdMain); } catch { }
                try { Native.UnregisterHotKey(form.Handle, HotKeyIdEmergency); } catch { }
            }
            CleanupHardwareState();
            if (menuFont != null) { try { menuFont.Dispose(); } catch { } menuFont = null; }
            if (ni != null) { ni.Visible = false; ni.Dispose(); }
            if (form != null) { form.Dispose(); form = null; }
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            try { SystemEvents.SessionEnding -= OnSessionEnding; } catch { }
            try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
            if (ipcServer != null) { ipcServer.Dispose(); ipcServer = null; }
            if (cfgWatcher != null) { cfgWatcher.Dispose(); cfgWatcher = null; }
            if (cfgDebounce != null) { cfgDebounce.Dispose(); cfgDebounce = null; }
            CleanupHardwareState();
            base.Dispose(disposing);
        }
    }

    // ---------------- 入口 ----------------
    internal static class Program
    {
        private static bool consoleAttached;

        private static bool EnsureConsole()
        {
            if (!Platform.IsWindows) return true;
            if (Console.IsOutputRedirected) return true;
            if (consoleAttached) return true;
            try
            {
                consoleAttached = Native.AttachConsole(Native.ATTACH_PARENT_PROCESS);
            }
            catch
            {
                consoleAttached = false;
            }
            return consoleAttached;
        }

        private static void WriteLineOut(string text, bool isError, bool allowGuiPopup, string title)
        {
            if (EnsureConsole())
            {
                if (isError) Console.Error.Write(text);
                else Console.Out.Write(text);
                if (!text.EndsWith("\n"))
                {
                    if (isError) Console.Error.WriteLine();
                    else Console.Out.WriteLine();
                }
            }
            else if (allowGuiPopup)
            {
                MessageBox.Show(text, title, MessageBoxButtons.OK,
                    isError ? MessageBoxIcon.Error : MessageBoxIcon.Information);
            }
        }

        private static string UsageText()
        {
            return "diode v" + AppInfo.Version + " - One-click dim/brighten every monitor\n"
                 + "\n"
                 + "Usage:\n"
                 + "  diode.exe                       Start tray app\n"
                 + "  diode.exe --dim                 Set every monitor to configured Dim\n"
                 + "  diode.exe --bright              Set every monitor to configured Bright\n"
                 + "  diode.exe --toggle              Toggle between Dim and Bright\n"
                 + "  diode.exe --set <0-100>         Set every monitor to brightness percent\n"
                 + "  diode.exe --blackout <on|off|toggle>\n"
                 + "                                  Control capture-excluded blackout overlay (requires tray)\n"
                 + "  diode.exe --status [--json]     Print current state and monitors\n"
                 + "  diode.exe --diag [--gui|silent] Write diagnostics report to Desktop and print\n"
                 + "  diode.exe --version             Print version\n"
                 + "  diode.exe --help                Print this help\n";
        }

        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                string a0 = args[0].ToLowerInvariant();
                string pipeName = Ipc.DefaultPipeName();

                if (a0 == "--version" || a0 == "-v" || a0 == "/version")
                {
                    WriteLineOut("diode " + AppInfo.Version, false, true, "diode");
                    return 0;
                }

                if (a0 == "--help" || a0 == "-h" || a0 == "/?")
                {
                    WriteLineOut(UsageText(), false, true, "diode");
                    return 0;
                }

                if (a0 == "--dim" || a0 == "/dim")
                {
                    int ec; string output;
                    if (IpcClient.TrySend(pipeName, "dim", 3000, out ec, out output))
                    {
                        if (!string.IsNullOrEmpty(output)) WriteLineOut(output, ec != 0, false, "diode");
                        return ec;
                    }
                    Config c = Config.Load();
                    ApplyResult r = Bright.SetAll(c.Dim, c);
                    WriteLineOut(r.Summary, false, false, "diode");
                    return 0;
                }

                if (a0 == "--bright" || a0 == "/bright")
                {
                    int ec; string output;
                    if (IpcClient.TrySend(pipeName, "bright", 3000, out ec, out output))
                    {
                        if (!string.IsNullOrEmpty(output)) WriteLineOut(output, ec != 0, false, "diode");
                        return ec;
                    }
                    Config c = Config.Load();
                    ApplyResult r = Bright.SetAll(c.Bright, c);
                    WriteLineOut(r.Summary, false, false, "diode");
                    return 0;
                }

                if (a0 == "--toggle" || a0 == "/toggle")
                {
                    int ec; string output;
                    if (IpcClient.TrySend(pipeName, "toggle", 3000, out ec, out output))
                    {
                        if (!string.IsNullOrEmpty(output)) WriteLineOut(output, ec != 0, false, "diode");
                        return ec;
                    }
                    Config c = Config.Load();
                    ApplyResult r = Bright.Toggle(c, false);
                    WriteLineOut(r.Summary, false, false, "diode");
                    return 0;
                }

                if (a0 == "--set" || a0 == "/set")
                {
                    int p;
                    if (args.Length < 2 || !int.TryParse(args[1], out p))
                    {
                        WriteLineOut("error: --set requires an integer between 0 and 100", true, false, "diode");
                        return 2;
                    }
                    p = Math.Max(0, Math.Min(100, p));
                    int ec; string output;
                    if (IpcClient.TrySend(pipeName, "set " + p, 3000, out ec, out output))
                    {
                        if (!string.IsNullOrEmpty(output)) WriteLineOut(output, ec != 0, false, "diode");
                        return ec;
                    }
                    Config c = Config.Load();
                    ApplyResult r = Bright.SetAll(p, c);
                    WriteLineOut(r.Summary, false, false, "diode");
                    return 0;
                }

                if (a0 == "--blackout" || a0 == "/blackout")
                {
                    if (args.Length < 2)
                    {
                        WriteLineOut("error: --blackout requires on, off, or toggle", true, false, "diode");
                        return 2;
                    }
                    string sub = args[1].ToLowerInvariant();
                    if (sub != "on" && sub != "off" && sub != "toggle")
                    {
                        WriteLineOut("error: --blackout requires on, off, or toggle", true, false, "diode");
                        return 2;
                    }
                    int ec; string output;
                    if (IpcClient.TrySend(pipeName, "blackout " + sub, 3000, out ec, out output))
                    {
                        if (!string.IsNullOrEmpty(output)) WriteLineOut(output, ec != 0, false, "diode");
                        return ec;
                    }
                    if (sub == "off")
                    {
                        WriteLineOut("blackout: no resident diode tray instance running", false, false, "diode");
                        return 0;
                    }
                    WriteLineOut("error: blackout overlay requires a running diode tray instance", true, false, "diode");
                    return 1;
                }

                if (a0 == "--status" || a0 == "/status")
                {
                    bool asJson = args.Length > 1 && args[1].ToLowerInvariant() == "--json";
                    int ec; string output;
                    if (IpcClient.TrySend(pipeName, asJson ? "status --json" : "status", 2000, out ec, out output))
                    {
                        WriteLineOut(output, ec != 0, false, "diode");
                        return ec;
                    }
                    Config c = Config.Load();
                    HotKeySpec hk = HotKeySpec.Parse(c.HotKey);
                    string s = Bright.BuildStatus(c, false, false, hk.Enabled ? "托盘未运行" : hk.Error, asJson);
                    WriteLineOut(s, false, false, "diode");
                    return 0;
                }

                if (a0 == "--diag" || a0 == "/diag")
                {
                    bool forceGui = false;
                    bool silent = false;
                    for (int i = 1; i < args.Length; i++)
                    {
                        string flag = args[i].ToLowerInvariant();
                        if (flag == "--gui") forceGui = true;
                        else if (flag == "silent" || flag == "--silent") silent = true;
                    }

                    string text;
                    int ec; string output;
                    if (IpcClient.TrySend(pipeName, "diag", 3000, out ec, out output) && ec == 0 && !string.IsNullOrEmpty(output))
                    {
                        text = output;
                    }
                    else
                    {
                        Config c = Config.Load();
                        HotKeySpec hk = HotKeySpec.Parse(c.HotKey);
                        text = Bright.Diagnostics(c, false, hk.Enabled ? "托盘未运行" : hk.Error);
                    }

                    try
                    {
                        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                        if (!string.IsNullOrEmpty(desktop) && Directory.Exists(desktop))
                        {
                            string path = Path.Combine(desktop, "diode-诊断.txt");
                            File.WriteAllText(path, text, new UTF8Encoding(true));
                        }
                    }
                    catch { }

                    if (forceGui)
                    {
                        MessageBox.Show(text, "diode 诊断", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else if (!silent)
                    {
                        WriteLineOut(text, false, true, "diode 诊断");
                    }
                    return 0;
                }

                WriteLineOut("error: unknown argument '" + args[0] + "'. Run diode.exe --help for usage.", true, false, "diode");
                return 2;
            }

            bool createdNew;
            string mutexName = "diode_SingleInstance_Mutex_" + Ipc.SanitizeName(Environment.UserName);
            using (Mutex m = new Mutex(true, mutexName, out createdNew))
            {
                if (!createdNew) return 0;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
            return 0;
        }
    }
}
