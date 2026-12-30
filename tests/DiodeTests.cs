using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using diode;

internal class FakeBackend : IDisplayBackend
{
    public List<MonItem> Monitors = new List<MonItem>();
    public int EnumerateCalls;
    public int ReleaseCalls;
    public int SetDdcDelayMs;
    public Func<IntPtr, uint, int, bool> OnSetDdc;
    public Func<MonItem, int, bool, bool> OnSetWmi;
    public Dictionary<IntPtr, int> DdcCallCount = new Dictionary<IntPtr, int>();
    public Dictionary<IntPtr, uint> LastDdcValue = new Dictionary<IntPtr, uint>();
    public Dictionary<string, uint> VcpValues = new Dictionary<string, uint>();
    public List<string> VcpWrites = new List<string>();
    public Dictionary<string, ushort[]> GammaRamps = new Dictionary<string, ushort[]>();
    public Dictionary<string, bool> GammaWriteAllowed = new Dictionary<string, bool>();
    public List<string> GammaWrites = new List<string>();
    public readonly object Gate = new object();

    public List<MonItem> Enumerate()
    {
        lock (Gate) { EnumerateCalls++; }
        return Monitors;
    }

    public void Release(List<MonItem> mons)
    {
        lock (Gate) { ReleaseCalls++; }
    }

    public bool SetDdcBrightness(IntPtr hPhysical, uint value)
    {
        if (SetDdcDelayMs > 0) Thread.Sleep(SetDdcDelayMs);
        int attempt;
        lock (Gate)
        {
            DdcCallCount.TryGetValue(hPhysical, out attempt);
            attempt++;
            DdcCallCount[hPhysical] = attempt;
            LastDdcValue[hPhysical] = value;
        }
        if (OnSetDdc != null) return OnSetDdc(hPhysical, value, attempt);
        return true;
    }

    public bool GetVcp(IntPtr hPhysical, byte code, out uint current, out uint max)
    {
        max = 100;
        string key = hPhysical.ToInt64() + ":" + code;
        lock (Gate)
        {
            if (VcpValues.TryGetValue(key, out current)) return true;
        }
        current = 0;
        return false;
    }

    public bool SetVcp(IntPtr hPhysical, byte code, uint value)
    {
        string key = hPhysical.ToInt64() + ":" + code;
        lock (Gate)
        {
            VcpValues[key] = value;
            VcpWrites.Add(key + "=" + value);
        }
        return true;
    }

    public bool SetWmiBrightness(MonItem mon, int percent, bool forceFirst)
    {
        if (OnSetWmi != null) return OnSetWmi(mon, percent, forceFirst);
        return false;
    }

    public bool GetGammaRamp(string deviceName, ushort[] ramp)
    {
        lock (Gate)
        {
            ushort[] stored;
            if (!GammaRamps.TryGetValue(deviceName, out stored)) return false;
            Array.Copy(stored, ramp, 768);
            return true;
        }
    }

    public bool SetGammaRamp(string deviceName, ushort[] ramp)
    {
        lock (Gate)
        {
            bool allowed = true;
            if (GammaWriteAllowed.ContainsKey(deviceName)) allowed = GammaWriteAllowed[deviceName];
            GammaWrites.Add(deviceName + ":" + ramp[255] + (allowed ? ":ok" : ":fail"));
            if (!allowed) return false;
            ushort[] copy = new ushort[768];
            Array.Copy(ramp, copy, 768);
            GammaRamps[deviceName] = copy;
            return true;
        }
    }

    public bool ProbeGamma(string deviceName)
    {
        lock (Gate)
        {
            if (GammaWriteAllowed.ContainsKey(deviceName)) return GammaWriteAllowed[deviceName];
            return GammaRamps.ContainsKey(deviceName);
        }
    }
}

internal class FakeBlackout : IBlackoutController
{
    public bool Active { get; private set; }
    public bool ExcludedFromCapture { get; private set; }
    public int ScreenCount { get { return LastBounds.Count; } }
    public List<Rectangle> LastBounds = new List<Rectangle>();
    public int ApplyCalls;
    public int HideCalls;

    public bool Apply(List<Rectangle> boundsList)
    {
        ApplyCalls++;
        LastBounds = new List<Rectangle>(boundsList);
        Active = boundsList.Count > 0;
        ExcludedFromCapture = Active;
        return Active;
    }

    public void Hide()
    {
        HideCalls++;
        LastBounds.Clear();
        Active = false;
        ExcludedFromCapture = false;
    }
}

internal static class DiodeTests
{
    private static int passed;
    private static int failed;

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new Exception("ASSERT FAILED: " + msg);
    }

    private static void AssertEq(object expected, object actual, string msg)
    {
        if (!object.Equals(expected, actual))
            throw new Exception("ASSERT FAILED: " + msg + " (expected=" + expected + ", actual=" + actual + ")");
    }

    private static void Reset(out FakeBackend fb, out FakeBlackout bo)
    {
        fb = new FakeBackend();
        bo = new FakeBlackout();
        Bright.Backend = fb;
        Bright.Blackout = bo;
        Bright.DdcRetryDelayMs = 0;
        Bright.PowerOnDelayMs = 0;
        Bright.ResetStateForTests();
        Config.ResetResolvedPathForTests();
    }

    private static MonItem MakeDdcMon(string dev, int handleId, uint min, uint cur, uint max, Rectangle bounds)
    {
        MonItem m = new MonItem();
        m.DeviceName = dev;
        m.DisplayName = "Monitor " + dev;
        m.InstancePath = @"MONITOR\TST000" + handleId + @"\{4d36e96e-e325-11ce-bfc1-08002be10318}\000" + handleId;
        m.Bounds = bounds;
        m.Ddc = true;
        m.Min = min;
        m.Cur = cur;
        m.Max = max;
        m.Physical.Add(new IntPtr(handleId));
        m.PhysicalDesc.Add("Fake DDC " + handleId);
        m.PhysicalRanges.Add(new uint[] { min, cur, max });
        return m;
    }

    private static ushort[] MakeCalibratedRamp()
    {
        ushort[] r = new ushort[768];
        for (int i = 0; i < 256; i++)
        {
            r[i] = (ushort)(i * 257);                  // R: full
            r[i + 256] = (ushort)(i * 200);            // G: warm tint
            r[i + 512] = (ushort)(i * 150);            // B: night light
        }
        return r;
    }

    private static void Run(string name, Action fn)
    {
        try
        {
            fn();
            passed++;
            Console.WriteLine("[PASS] " + name);
        }
        catch (Exception ex)
        {
            failed++;
            Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
        }
    }

    private static int Main()
    {
        Run("1. HardwareId & MatchMonitor & WMI fallback", delegate
        {
            AssertEq("AUO6DA8", Bright.HardwareId(@"MONITOR\AUO6DA8\{4d36}\0001"), "PnP id");
            AssertEq("AUO6DA8", Bright.HardwareId(@"DISPLAY\AUO6DA8\5&abc&0&UID256_0"), "WMI id");
            AssertEq("", Bright.HardwareId(""), "empty id");

            MonItem m1 = MakeDdcMon(@"\\.\DISPLAY1", 1, 0, 80, 100, new Rectangle(0, 0, 1920, 1080));
            m1.InstancePath = @"MONITOR\DEL40F0\{4d36}\0001";
            MonItem m2 = new MonItem();
            m2.DeviceName = @"\\.\DISPLAY2";
            m2.InstancePath = @"MONITOR\AUO6DA8\{4d36}\0002";
            List<MonItem> list = new List<MonItem> { m1, m2 };
            Assert(object.ReferenceEquals(m2, Bright.MatchMonitor(list, @"DISPLAY\auo6da8\5&1&UID256_0")), "case-insensitive match");
            Assert(Bright.MatchMonitor(list, @"DISPLAY\UNKNOWN\1") == null, "non-match should be null");

            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            m2.Ddc = false; m2.Wmi = true; m2.WmiFallback = true; m2.Cur = 70;
            bool gotForceFirst = false;
            fb.Monitors.Add(m2);
            fb.OnSetWmi = delegate (MonItem m, int p, bool ff) { gotForceFirst = ff; return true; };
            ApplyResult res = Bright.SetAll(0, new Config());
            Assert(gotForceFirst && res.WmiCount == 1, "WMI fallback flag forwarded");
        });

        Run("2. DDC read-ok + write-fail falls back to Gamma WITHOUT ResetGamma undo", delegate
        {
            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            MonItem m = MakeDdcMon(@"\\.\DISPLAY1", 10, 0, 80, 100, new Rectangle(0, 0, 1920, 1080));
            fb.Monitors.Add(m);
            fb.OnSetDdc = delegate { return false; };
            fb.GammaRamps[m.DeviceName] = MakeCalibratedRamp();
            fb.GammaWriteAllowed[m.DeviceName] = true;

            Config cfg = new Config();
            cfg.GammaMin = 0.10;
            ApplyResult res = Bright.SetAll(0, cfg);
            AssertEq(0, res.DdcCount, "ddc count should be 0");
            AssertEq(1, res.GammaCount, "gamma count should be 1");
            AssertEq(1, fb.GammaWrites.Count, "Gamma must be written ONCE (not undone by ResetGamma!)");
            Assert(fb.GammaRamps[m.DeviceName][255] < 10000, "Gamma ramp must stay dimmed");
        });

        Run("3. DDC transient failure succeeds on retry #2", delegate
        {
            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            MonItem m = MakeDdcMon(@"\\.\DISPLAY1", 20, 0, 100, 100, new Rectangle(0, 0, 1920, 1080));
            fb.Monitors.Add(m);
            fb.OnSetDdc = delegate (IntPtr h, uint v, int attempt) { return attempt >= 2; };

            ApplyResult res = Bright.SetAll(0, new Config());
            AssertEq(1, res.DdcCount, "should succeed via DDC retry");
            AssertEq(0, res.GammaCount, "should not fall back to Gamma");
            AssertEq(2, fb.DdcCallCount[new IntPtr(20)], "must call DDC exactly twice");
        });

        Run("4. Gamma scales calibrated LUT on dim and restores exact LUT on brighten", delegate
        {
            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            MonItem m = new MonItem();
            m.DeviceName = @"\\.\DISPLAY1";
            m.DisplayName = "Calibrated";
            ushort[] orig = MakeCalibratedRamp();
            fb.GammaRamps[m.DeviceName] = (ushort[])orig.Clone();
            fb.GammaWriteAllowed[m.DeviceName] = true;
            fb.Monitors.Add(m);

            Config cfg = new Config();
            cfg.GammaMin = 0.20;
            ApplyResult dim = Bright.SetAll(0, cfg);
            AssertEq(1, dim.GammaCount, "dimmed via gamma");
            ushort[] dimmed = fb.GammaRamps[m.DeviceName];
            AssertEq((int)Math.Round(orig[255] * 0.20), (int)dimmed[255], "R scaled");
            AssertEq((int)Math.Round(orig[256 + 255] * 0.20), (int)dimmed[256 + 255], "G scaled preserving tint");
            AssertEq((int)Math.Round(orig[512 + 255] * 0.20), (int)dimmed[512 + 255], "B scaled preserving tint");

            ApplyResult bright = Bright.SetAll(100, cfg);
            AssertEq(1, bright.GammaCount, "restored via gamma");
            ushort[] restored = fb.GammaRamps[m.DeviceName];
            for (int i = 0; i < 768; i++)
                AssertEq((int)orig[i], (int)restored[i], "exact LUT restore at index " + i);
        });

        Run("5. Toggle calls Enumerate() exactly ONCE", delegate
        {
            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            fb.Monitors.Add(MakeDdcMon(@"\\.\DISPLAY1", 30, 0, 90, 100, new Rectangle(0, 0, 1920, 1080)));
            Config cfg = new Config();
            ApplyResult res = Bright.Toggle(cfg, false);
            AssertEq(1, fb.EnumerateCalls, "single enumerate call");
            AssertEq(1, fb.ReleaseCalls, "single release call");
            Assert(res.IsDark && res.TargetPercent == 0, "should toggle 90% -> 0%");
        });

        Run("6. Parallel multi-monitor apply (3 x 80ms completes < 200ms)", delegate
        {
            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            fb.SetDdcDelayMs = 80;
            fb.Monitors.Add(MakeDdcMon(@"\\.\DISPLAY1", 41, 0, 80, 100, new Rectangle(0, 0, 1920, 1080)));
            fb.Monitors.Add(MakeDdcMon(@"\\.\DISPLAY2", 42, 0, 80, 100, new Rectangle(1920, 0, 1920, 1080)));
            fb.Monitors.Add(MakeDdcMon(@"\\.\DISPLAY3", 43, 0, 80, 100, new Rectangle(3840, 0, 1920, 1080)));

            // Warm up thread pool once
            ThreadPool.SetMinThreads(8, 8);
            Stopwatch sw = Stopwatch.StartNew();
            ApplyResult res = Bright.SetAll(0, new Config());
            sw.Stop();
            AssertEq(3, res.DdcCount, "all 3 monitors updated");
            Assert(sw.ElapsedMilliseconds < 200, "expected < 200ms, got " + sw.ElapsedMilliseconds + "ms");
        });

        Run("7. DDC Contrast VCP 0x12 save / dim / restore", delegate
        {
            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            MonItem m = MakeDdcMon(@"\\.\DISPLAY1", 50, 0, 80, 100, new Rectangle(0, 0, 1920, 1080));
            fb.Monitors.Add(m);
            fb.VcpValues["50:" + Native.VCP_CONTRAST] = 75;

            Config cfg = new Config();
            cfg.DdcContrast = true;
            Bright.SetAll(0, cfg);
            AssertEq((uint)0, fb.VcpValues["50:" + Native.VCP_CONTRAST], "contrast dimmed to 0");
            Bright.SetAll(100, cfg);
            AssertEq((uint)75, fb.VcpValues["50:" + Native.VCP_CONTRAST], "contrast restored to 75");
        });

        Run("8. DDC PowerOff VCP 0xD6 opt-in on/off (untouched when disabled)", delegate
        {
            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            MonItem m = MakeDdcMon(@"\\.\DISPLAY1", 60, 0, 80, 100, new Rectangle(0, 0, 1920, 1080));
            fb.Monitors.Add(m);

            Config cfgOff = new Config();
            cfgOff.DdcPowerOff = false;
            Bright.SetAll(0, cfgOff);
            AssertEq(0, fb.VcpWrites.Count, "VCP 0xD6 untouched when disabled");

            Config cfgOn = new Config();
            cfgOn.DdcPowerOff = true;
            Bright.SetAll(0, cfgOn);
            Assert(fb.VcpWrites.Contains("60:" + Native.VCP_POWER_MODE + "=4"), "power off VCP 0xD6=4 sent");
            Bright.SetAll(100, cfgOn);
            Assert(fb.VcpWrites.Contains("60:" + Native.VCP_POWER_MODE + "=1"), "power on VCP 0xD6=1 sent");
        });

        Run("9. Blackout modes: auto, always, off", delegate
        {
            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            MonItem good = MakeDdcMon(@"\\.\DISPLAY1", 70, 0, 80, 100, new Rectangle(0, 0, 1920, 1080));
            MonItem bad = new MonItem();
            bad.DeviceName = @"\\.\DISPLAY2";
            bad.DisplayName = "HDR Blocked";
            bad.Bounds = new Rectangle(1920, 0, 2560, 1440);
            fb.GammaWriteAllowed[bad.DeviceName] = false;
            fb.Monitors.Add(good);
            fb.Monitors.Add(bad);

            Config cfg = new Config();
            cfg.Blackout = "auto";
            ApplyResult rAuto = Bright.SetAll(0, cfg);
            Assert(rAuto.BlackoutActive && bo.ScreenCount == 1, "auto should cover ONLY failed monitor");
            AssertEq(bad.Bounds, bo.LastBounds[0], "auto should target DISPLAY2 bounds");

            cfg.Blackout = "always";
            ApplyResult rAlways = Bright.SetAll(0, cfg);
            Assert(rAlways.BlackoutActive && bo.ScreenCount == 2, "always should cover all monitors");

            cfg.Blackout = "off";
            ApplyResult rOff = Bright.SetAll(0, cfg);
            Assert(!rOff.BlackoutActive && !bo.Active, "off must never activate blackout");

            cfg.Blackout = "always";
            Bright.SetAll(0, cfg);
            Assert(bo.Active, "blackout re-enabled");
            Bright.SetAll(100, cfg);
            Assert(!bo.Active, "brightening must hide blackout");
        });

        Run("10. Config round-trip, clamping, mtime hot-reload, and read-only fallback", delegate
        {
            string tmp = Path.Combine(Path.GetTempPath(), "diode_test_" + Guid.NewGuid().ToString("N"));
            string exeDir = Path.Combine(tmp, "exe");
            string appData = Path.Combine(tmp, "appdata");
            Directory.CreateDirectory(exeDir);
            Directory.CreateDirectory(appData);
            try
            {
                string p = Path.Combine(exeDir, "config.ini");
                Config c = new Config();
                c.Dim = -50;
                c.Bright = 200;
                c.GammaMin = 0.001;
                c.HotKey = "Win+Shift+D";
                c.Blackout = "ALWAYS";
                c.DdcContrast = true;
                c.DdcPowerOff = true;
                c.Notify = "all";
                c.SaveTo(p);

                DateTime t1 = Config.LastWriteUtc(p);
                Config loaded = Config.LoadFrom(p, false);
                AssertEq(0, loaded.Dim, "dim clamped to 0");
                AssertEq(100, loaded.Bright, "bright clamped to 100");
                Assert(Math.Abs(loaded.GammaMin - 0.02) < 1e-6, "gammamin clamped to 0.02");
                AssertEq("Win+Shift+D", loaded.HotKey, "hotkey preserved");
                AssertEq("always", loaded.Blackout, "blackout normalized");
                Assert(loaded.DdcContrast && loaded.DdcPowerOff, "booleans preserved");
                AssertEq("all", loaded.Notify, "notify preserved");

                // Modify file and ensure mtime can be detected as changed
                loaded.Dim = 15;
                loaded.SaveTo(p);
                File.SetLastWriteTimeUtc(p, t1.AddSeconds(5));
                DateTime t2 = Config.LastWriteUtc(p);
                Assert(t2 != t1, "mtime must reflect update");

                // Writable dir resolves locally
                AssertEq(p, Config.ResolveFilePath(exeDir, appData), "writable dir uses local config.ini");

                // Read-only dir falls back to AppData/diode/config.ini
                string roDir = Path.Combine(tmp, "readonly");
                Directory.CreateDirectory(roDir);
                if (!Platform.IsWindows)
                {
                    Process.Start("chmod", "555 \"" + roDir + "\"").WaitForExit();
                    string resolved = Config.ResolveFilePath(roDir, appData);
                    string expected = Path.Combine(Path.Combine(appData, "diode"), "config.ini");
                    AssertEq(expected, resolved, "read-only dir must fall back to AppData");
                    Process.Start("chmod", "755 \"" + roDir + "\"").WaitForExit();
                }
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        });

        Run("11. HotKeySpec parsing and tooltip 63-char / no-dangling checks", delegate
        {
            HotKeySpec s1 = HotKeySpec.Parse("B");
            Assert(s1.Enabled && s1.DisplayText == "Ctrl+Alt+B" && s1.VirtualKey == (uint)'B', "single key default Ctrl+Alt");

            HotKeySpec s2 = HotKeySpec.Parse("Ctrl+Alt+B");
            Assert(s2.Enabled && s2.DisplayText == "Ctrl+Alt+B" && s2.Modifiers == (Native.MOD_CONTROL | Native.MOD_ALT), "explicit Ctrl+Alt+B");

            HotKeySpec s3 = HotKeySpec.Parse("Win+Shift+F12");
            Assert(s3.Enabled && s3.DisplayText == "Win+Shift+F12" && s3.VirtualKey == 0x7B, "Win+Shift+F12");

            HotKeySpec s4 = HotKeySpec.Parse("   ");
            Assert(!s4.Enabled && s4.Error == "", "blank disables hotkey");

            HotKeySpec s5 = HotKeySpec.Parse("Bogus+Z");
            Assert(!s5.Enabled && s5.Error.Length > 0, "invalid modifier rejected");

            HotKeySpec s6 = HotKeySpec.Parse("Ctrl+NopeKey");
            Assert(!s6.Enabled && s6.Error.Length > 0, "invalid key rejected");

            string tipOff = Bright.FormatTip("");
            Assert(!tipOff.Contains("Ctrl+Alt+"), "disabled hotkey must not leave dangling prefix");
            string tipLong = Bright.FormatTip(new string('X', 100));
            Assert(tipLong.Length <= 63, "tooltip must be <= 63 chars");
        });

        Run("12. Named Pipe IpcServer + IpcClient round-trip", delegate
        {
            string pipe = "diode_test_pipe_" + Guid.NewGuid().ToString("N");
            string diagText = "第一行\n显示器: 中文测试\n第三行";
            List<string> received = new List<string>();
            using (IpcServer srv = new IpcServer(pipe, delegate (string cmd)
            {
                lock (received) { received.Add(cmd); }
                if (cmd == "status --json") return new IpcResponse(0, "{\"ok\":true}");
                if (cmd == "diag") return new IpcResponse(0, diagText);
                if (cmd == "empty") return new IpcResponse(0, "");
                return new IpcResponse(0, "ack:" + cmd);
            }))
            {
                Thread.Sleep(50);
                string[] cmds = new string[] { "dim", "bright", "toggle", "set 42", "status --json", "diag", "empty" };
                foreach (string c in cmds)
                {
                    int ec; string outText;
                    bool ok = IpcClient.TrySend(pipe, c, 2000, out ec, out outText);
                    Assert(ok && ec == 0, "IPC round-trip failed for: " + c);
                    if (c == "status --json") AssertEq("{\"ok\":true}", outText, "status json payload");
                    else if (c == "diag") AssertEq(diagText, outText, "diag multiline CJK payload");
                    else if (c == "empty") AssertEq("", outText, "empty payload");
                    else AssertEq("ack:" + c, outText, "ack payload for " + c);
                }
                AssertEq(7, received.Count, "all 7 IPC commands received");
            }
        });

        Run("13. CurrentPercent math & Gamma-only direction fallback", delegate
        {
            MonItem ddc = MakeDdcMon(@"\\.\DISPLAY1", 80, 20, 60, 100, new Rectangle(0, 0, 1920, 1080)); // 50%
            MonItem wmi = new MonItem(); wmi.DeviceName = @"\\.\DISPLAY2"; wmi.Wmi = true; wmi.Cur = 100; // 100%
            AssertEq(75, Bright.CurrentPercent(new List<MonItem> { ddc, wmi }), "avg (50+100)/2 = 75");

            MonItem gammaOnly = new MonItem();
            gammaOnly.DeviceName = @"\\.\DISPLAY3";
            AssertEq(-1, Bright.CurrentPercent(new List<MonItem> { gammaOnly }), "gamma-only returns -1");

            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            fb.Monitors.Add(gammaOnly);
            fb.GammaRamps[gammaOnly.DeviceName] = MakeCalibratedRamp();
            fb.GammaWriteAllowed[gammaOnly.DeviceName] = true;
            ApplyResult r1 = Bright.Toggle(new Config(), false);
            Assert(r1.IsDark, "lastIsDark=false should toggle to dark");
            ApplyResult r2 = Bright.Toggle(new Config(), true);
            Assert(!r2.IsDark, "lastIsDark=true should toggle to bright");
        });

        Run("14. JSON escaping for quotes, backslashes, and CJK monitor names", delegate
        {
            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            MonItem m = MakeDdcMon(@"\\.\DISPLAY1", 90, 0, 50, 100, new Rectangle(0, 0, 1920, 1080));
            m.DisplayName = "戴尔 \"UltraSharp\" \\ 27寸";
            fb.Monitors.Add(m);

            string json = Bright.BuildStatus(new Config(), false, true, "", true);
            Assert(json.Contains("戴尔 \\\"UltraSharp\\\" \\\\ 27寸"), "escaped name missing in JSON: " + json);
            Assert(json.Contains("\"device\":\"\\\\\\\\.\\\\DISPLAY1\""), "escaped device missing in JSON: " + json);
            Assert(json.Contains("\"version\":\"" + AppInfo.Version + "\""), "version present");
        });

        Run("15. TrayIcon.Render bright amber vs dark slate-blue pixels", delegate
        {
            using (Bitmap bright = TrayIcon.Render(32, false))
            using (Bitmap dark = TrayIcon.Render(32, true))
            {
                Color cornerB = bright.GetPixel(0, 0);
                Color cornerD = dark.GetPixel(0, 0);
                AssertEq(0, (int)cornerB.A, "bright corner transparent");
                AssertEq(0, (int)cornerD.A, "dark corner transparent");

                Color midB = bright.GetPixel(15, 16);
                Color midD = dark.GetPixel(15, 16);
                Assert(midB.A == 255 && midB.R > 200 && midB.B < 100, "bright diode center should be amber, got " + midB);
                Assert(midD.A == 255 && midD.B > midD.R, "dark diode center should be slate-blue, got " + midD);
            }
        });

        Run("16. Rapid Toggle ignores stale/bouncing hardware readback when trustHardwareReadback=false", delegate
        {
            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            MonItem wmi = new MonItem();
            wmi.DeviceName = @"\\.\DISPLAY1";
            wmi.Wmi = true;
            wmi.Cur = 100;
            wmi.Min = 0;
            wmi.Max = 100;
            fb.Monitors.Add(wmi);
            int lastWmi = -1;
            fb.OnSetWmi = delegate(MonItem m, int p, bool f) { lastWmi = p; return true; };

            Config cfg = new Config();
            ApplyResult r1 = Bright.Toggle(cfg, false, false);
            AssertEq(0, r1.TargetPercent, "first toggle goes dark (0)");
            AssertEq(0, lastWmi, "first toggle writes WMI=0");
            Assert(r1.IsDark, "first toggle sets IsDark=true");

            // 模拟 Windows ACPI/WMI 瞬时回弹仍报 100：在稳定窗口内应按状态翻转到 100 而非卡在 0
            wmi.Cur = 100;
            ApplyResult r2 = Bright.Toggle(cfg, true, false);
            AssertEq(100, r2.TargetPercent, "rapid second toggle ignores bouncing WMI=100 and brightens to 100");
            AssertEq(100, lastWmi, "second toggle writes WMI=100");
            Assert(!r2.IsDark, "second toggle sets IsDark=false");

            // 超过稳定窗口后重新信任硬件回读（例如外部改到了 100）
            ApplyResult r3 = Bright.Toggle(cfg, true, true);
            AssertEq(0, r3.TargetPercent, "settled toggle trusts hardware readback=100 and dims to 0");
            AssertEq(0, lastWmi, "third toggle writes WMI=0");
            Assert(r3.IsDark, "third toggle sets IsDark=true");
        });

        Run("17. Bright.VerifyAndReapplyWmi heals bounced WMI brightness and skips when settled", delegate
        {
            FakeBackend fb; FakeBlackout bo;
            Reset(out fb, out bo);
            MonItem wmi = new MonItem();
            wmi.DeviceName = @"\\.\DISPLAY1";
            wmi.Wmi = true;
            wmi.Cur = 0;
            wmi.Min = 0;
            wmi.Max = 100;
            fb.Monitors.Add(wmi);
            int calls = 0;
            int lastWmi = -1;
            fb.OnSetWmi = delegate(MonItem m, int p, bool f) { calls++; lastWmi = p; return true; };

            bool healed = Bright.VerifyAndReapplyWmi(100);
            Assert(healed, "bounced WMI=0 when target=100 should trigger reapply");
            AssertEq(1, calls, "reapply called exactly once");
            AssertEq(100, lastWmi, "reapply sets WMI=100");

            wmi.Cur = 100;
            bool healed2 = Bright.VerifyAndReapplyWmi(100);
            Assert(!healed2, "settled WMI=100 should not trigger reapply");
            AssertEq(1, calls, "no extra WMI write when settled");
        });

        Console.WriteLine();
        Console.WriteLine("Summary: " + passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }
}
