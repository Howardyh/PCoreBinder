using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows;

namespace PCoreBinder
{
    public static class Program
    {
        private const string SingleInstanceMutexName = @"Local\PCoreBinder_SingleInstance_Mutex";
        private const string ShowWindowEventName = @"Local\PCoreBinder_ShowWindow_Event";

        [STAThread]
        public static int Main(string[] args)
        {
            bool selfTest = false;
            string screenshotDir = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase))
                {
                    selfTest = true;
                }
                else if (string.Equals(a, "--screenshot", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1])) return 2;
                    screenshotDir = args[i + 1];
                    i++;
                }
            }

            if (selfTest)
            {
                return RunSelfTests();
            }

            if (!string.IsNullOrEmpty(screenshotDir))
            {
                return RunScreenshotCapture(screenshotDir);
            }

            // 先建立自动重置事件，避免第二次启动恰好落在创建互斥体与事件之间。
            using (EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName))
            using (Mutex mutex = new Mutex(false, SingleInstanceMutexName))
            {
                bool owner;
                try { owner = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { owner = true; }
                if (!owner)
                {
                    showEvent.Set();
                    return 0;
                }
                try
                {
                    return RunTrayApplication(showEvent);
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }

        private static int RunTrayApplication(EventWaitHandle showEvent)
        {
            CpuTopologyService topology = new CpuTopologyService();
            AntiCheatGuard guard = new AntiCheatGuard();
            string cfgPath = AppConfig.DefaultConfigPath;
            AppConfig config = AppConfig.Load(cfgPath);
            ProcessMonitorService monitor = new ProcessMonitorService(topology, guard, config);
            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            using (MainWindow win = new MainWindow(topology, guard, config, monitor, cfgPath, IsAdministrator(), false))
            {
                RegisteredWaitHandle registration = ThreadPool.RegisterWaitForSingleObject(showEvent,
                    delegate(object state, bool timedOut)
                    {
                        if (win.Dispatcher.HasShutdownStarted) return;
                        win.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (!win.ForceExit && !win.Dispatcher.HasShutdownStarted) win.ShowFromTray();
                        }));
                    }, null, Timeout.Infinite, false);
                try
                {
                    return app.Run(win);
                }
                finally
                {
                    registration.Unregister(null);
                }
            }
        }

        public static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        private static int RunScreenshotCapture(string outDir)
        {
            try
            {
                if (!Directory.Exists(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                CpuTopologyService topology = new CpuTopologyService();
                AntiCheatGuard guard = new AntiCheatGuard();
                AppConfig cfg = AppConfig.CreateDefault();
                cfg.AutoMonitorEnabled = true;

                PresetItem p1 = new PresetItem { ProcessName = "cs2.exe", DisplayName = "反恐精英 2 (CS2)", Enabled = true, RuntimeStatusText = "运行中 · 已绑大核 (PID 18420)", RuntimeStatusKind = "pcore" };
                PresetItem p2 = new PresetItem { ProcessName = "Cyberpunk2077.exe", DisplayName = "赛博朋克 2077", Enabled = true, RuntimeStatusText = "未运行", RuntimeStatusKind = "idle" };
                PresetItem p3 = new PresetItem { ProcessName = "VALORANT-Win64-Shipping.exe", DisplayName = "无畏契约 (Vanguard)", Enabled = true, RuntimeStatusText = "受反作弊保护跳过", RuntimeStatusKind = "shield" };
                cfg.Presets.Add(p1);
                cfg.Presets.Add(p2);
                cfg.Presets.Add(p3);

                for (int i = 0; i < cfg.BackgroundRules.Count; i++)
                {
                    BackgroundRuleItem r = cfg.BackgroundRules[i];
                    if (r.ProcessName == "msedge.exe") { r.RuntimeStatusText = "已压小核 (12)"; r.RuntimeStatusKind = "ecore"; }
                    else if (r.ProcessName == "Weixin.exe") { r.RuntimeStatusText = "已压小核 (3)"; r.RuntimeStatusKind = "ecore"; }
                    else if (r.ProcessName == "Discord.exe") { r.RuntimeStatusText = "运行中 (4)"; r.RuntimeStatusKind = "normal"; }
                    else if (r.ProcessName == "steamwebhelper.exe") { r.RuntimeStatusText = "已压小核 (6)"; r.RuntimeStatusKind = "ecore"; }
                    else if (r.ProcessName == "CloudMusic.exe") { r.RuntimeStatusText = "已压小核 (2)"; r.RuntimeStatusKind = "ecore"; }
                }

                ProcessMonitorService monitor = new ProcessMonitorService(topology, guard, cfg);
                monitor.IsDemoMode = true;
                monitor.AddLog(LogLevel.Info, "PCoreBinder 已启动 | 拓扑识别: " + topology.SummaryText);
                monitor.AddLog(LogLevel.Success, "自动绑定大核成功：cs2.exe (PID 18420) -> CPU " + topology.PCoreRangeText + " (0x" + topology.PCoreMask.ToString("X") + ")");
                monitor.AddLog(LogLevel.Shield, "VALORANT-Win64-Shipping.exe (PID 9312) 拒绝访问 (错误码 5)，已熔断，不再重试");
                monitor.AddLog(LogLevel.Success, "后台压小核完成：已将 23 个后台进程限制至小核 CPU " + topology.ECoreRangeText + "（豁免 2 个）");

                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                MainWindow win = new MainWindow(topology, guard, cfg, monitor, null, true, true);
                win.ShowActivated = false;
                win.ShowInTaskbar = false;
                win.Show();

                List<RunningProcessInfo> demoProcs = new List<RunningProcessInfo>();
                demoProcs.Add(new RunningProcessInfo { Pid = 18420, BaseName = "cs2", ProcessName = "cs2.exe", WindowTitle = "Counter-Strike 2", HasVisibleWindow = true, Kind = AffinityKind.PCoreOnly, StatusText = "仅大核", IsPreset = true });
                demoProcs.Add(new RunningProcessInfo { Pid = 9312, BaseName = "VALORANT-Win64-Shipping", ProcessName = "VALORANT-Win64-Shipping.exe", WindowTitle = "VALORANT", HasVisibleWindow = true, Kind = AffinityKind.Unknown, StatusText = "已熔断保护", IsCircuitBroken = true, IsPreset = true });
                demoProcs.Add(new RunningProcessInfo { Pid = 14208, BaseName = "msedge", ProcessName = "msedge.exe", WindowTitle = "Microsoft Edge", HasVisibleWindow = true, Kind = AffinityKind.ECoreOnly, StatusText = "仅小核" });
                demoProcs.Add(new RunningProcessInfo { Pid = 7740, BaseName = "Discord", ProcessName = "Discord.exe", WindowTitle = "Discord - 语音开黑频道", HasVisibleWindow = true, Kind = AffinityKind.AllCores, StatusText = "全核默认" });
                demoProcs.Add(new RunningProcessInfo { Pid = 11264, BaseName = "steam", ProcessName = "steam.exe", WindowTitle = "Steam", HasVisibleWindow = true, Kind = AffinityKind.AllCores, StatusText = "全核默认" });
                demoProcs.Add(new RunningProcessInfo { Pid = 6320, BaseName = "obs64", ProcessName = "obs64.exe", WindowTitle = "OBS Studio 30.2", HasVisibleWindow = true, Kind = AffinityKind.AllCores, StatusText = "全核默认" });
                demoProcs.Add(new RunningProcessInfo { Pid = 2816, BaseName = "Weixin", ProcessName = "Weixin.exe", WindowTitle = "微信", HasVisibleWindow = true, Kind = AffinityKind.ECoreOnly, StatusText = "仅小核" });
                win.PopulateRunningProcessRows(demoProcs);

                win.CaptureTabScreenshot(0, Path.Combine(outDir, "01_overview_presets.png"));
                win.CaptureTabScreenshot(1, Path.Combine(outDir, "02_running_processes.png"));
                win.CaptureTabScreenshot(2, Path.Combine(outDir, "03_background_ecore.png"));
                win.CaptureTabScreenshot(3, Path.Combine(outDir, "04_security_settings.png"));

                win.ForceExit = true;
                win.Close();
                app.Shutdown();
                return 0;
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(outDir, "screenshot_error.txt"), ex.ToString()); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return 1;
            }
        }

        private static bool Applied(ApplyResult result)
        {
            return result.Status == ApplyStatus.Success || result.Status == ApplyStatus.AlreadyBound;
        }

        private static bool CheckSelfMask(AntiCheatGuard guard, int pid, string name, ulong target, Action<string> log)
        {
            ApplyResult result = guard.TryApplyToSelfForTest(target, null, false);
            ApplyResult read = guard.InspectSelfForTest(false);
            if (Applied(result) && read.Status == ApplyStatus.Success && read.PreviousMask == target && target != 0)
            {
                log(string.Format("[PASS] {0}: 当前进程 (PID {1}) 掩码已验证为 0x{2:X}", name, pid, target));
                return true;
            }
            log(string.Format("[FAIL] {0}: {1}, mask=0x{2:X}, expected=0x{3:X}", name, result.Message, read.PreviousMask, target));
            return false;
        }

        private static int RunSelfTests()
        {
            int failures = 0;
            List<string> lines = new List<string>();
            Action<string> log = delegate(string s)
            {
                lines.Add(s);
            };

            try
            {
                // 测试 1：CPU 拓扑识别
                CpuTopologyService topo = new CpuTopologyService();
                bool topoOk = topo.TotalLogicalCores > 0 && topo.PCoreMask != 0 && topo.AllCoreMask != 0
                    && topo.TotalLogicalCores == topo.PCoreLogicalCount + topo.ECoreLogicalCount
                    && (topo.PCoreMask & topo.ECoreMask) == 0
                    && (topo.PCoreMask | topo.ECoreMask) == topo.AllCoreMask
                    && topo.PCorePrimaryMask != 0 && (topo.PCorePrimaryMask & ~topo.PCoreMask) == 0
                    && topo.PCoreCpuSetIds.Length == topo.PCoreLogicalCount
                    && topo.ECoreCpuSetIds.Length == topo.ECoreLogicalCount;
                if (topoOk)
                {
                    log(string.Format("[PASS] CPU Topology: {0} | Total={1}, PCores={2} (0x{3:X}), ECores={4} (0x{5:X}), HT={6}",
                        topo.CpuName, topo.TotalLogicalCores, topo.PCoreLogicalCount, topo.PCoreMask,
                        topo.ECoreLogicalCount, topo.ECoreMask, topo.HyperThreadingEnabled));
                }
                else
                {
                    throw new InvalidOperationException("CPU Topology detection invalid. " + topo.SummaryText);
                }

                // 测试 2：反作弊与桌面核心保护黑名单拦截
                AntiCheatGuard guard = new AntiCheatGuard();
                string[] blockedSamples = new string[] { "SGuard64.exe", "vgc.exe", "EasyAntiCheat.exe", "BEService.exe", "audiodg.exe", "dwm.exe", "PCoreBinder.exe" };
                bool blOk = true;
                for (int i = 0; i < blockedSamples.Length; i++)
                {
                    ApplyResult r = guard.TryApplyAffinity(999999, blockedSamples[i], topo.PCoreMask, null, false, true);
                    if (r.Status != ApplyStatus.BlockedBlacklist)
                    {
                        blOk = false;
                        log("[FAIL] Blacklist did not block: " + blockedSamples[i]);
                    }
                }
                if (blOk)
                {
                    log(string.Format("[PASS] AntiCheat Blacklist: 全部 {0} 个反作弊/系统关键样本均被精准拦截（零句柄请求）", blockedSamples.Length));
                }
                else
                {
                    failures++;
                }

                // 测试 3：对当前测试进程自身验证大核绑定、小核压制与全核还原（不启动任何外部子进程）
                int selfPid;
                using (Process current = Process.GetCurrentProcess()) selfPid = current.Id;
                ApplyResult before = guard.InspectSelfForTest(true);
                if (before.Status != ApplyStatus.Success || before.PreviousMask == 0 || before.PreviousCpuSetIds == null)
                    throw new InvalidOperationException("无法取得自身原始快照，停止写入。" + before.Message);

                bool softAttempted = false;
                try
                {
                    if (!CheckSelfMask(guard, selfPid, "Bind P-Core", topo.PCoreMask, log)) failures++;
                    if (topo.ECoreMask != 0 && !CheckSelfMask(guard, selfPid, "Demote E-Core", topo.ECoreMask, log)) failures++;
                    if (!CheckSelfMask(guard, selfPid, "Restore All Cores", topo.AllCoreMask, log)) failures++;

                    softAttempted = true;
                    ApplyResult soft = guard.TryApplyToSelfForTest(topo.PCoreMask, topo.PCoreCpuSetIds, true);
                    ApplyResult read = guard.InspectSelfForTest(true);
                    if (Applied(soft) && read.Status == ApplyStatus.Success && read.PreviousMask == topo.AllCoreMask
                        && AntiCheatGuard.SameCpuSets(read.PreviousCpuSetIds, topo.PCoreCpuSetIds))
                        log("[PASS] CPU Sets: 大核软引导回读一致，硬掩码保持全核");
                    else
                    {
                        log("[FAIL] CPU Sets: " + soft.Message);
                        failures++;
                    }
                }
                finally
                {
                    if (softAttempted) guard.TryApplyToSelfForTest(before.PreviousMask, before.PreviousCpuSetIds, true);
                    guard.TryApplyToSelfForTest(before.PreviousMask, null, false);
                    ApplyResult after = guard.InspectSelfForTest(true);
                    if (after.Status == ApplyStatus.Success && after.PreviousMask == before.PreviousMask
                        && AntiCheatGuard.SameCpuSets(after.PreviousCpuSetIds, before.PreviousCpuSetIds))
                        log("[PASS] Restore Snapshot: 自身原始掩码与默认 CPU Sets 均已还原");
                    else
                    {
                        log("[FAIL] Restore Snapshot: 原始状态回读不一致");
                        failures++;
                    }
                }

                // 测试 4：JSON 配置持久化往返一致性
                string tmpCfg = Path.Combine(Path.GetTempPath(), "pcorebinder_" + Guid.NewGuid().ToString("N") + ".tmp.json");
                try
                {
                    AppConfig src = AppConfig.CreateDefault();
                    if (!src.Save(tmpCfg)) throw new IOException("配置文件初次写入失败");
                    src.AutoMonitorEnabled = false;
                    src.BindDelaySeconds = 5;
                    src.AutoDemoteBgOnGame = true;
                    src.Presets.Add(new PresetItem { ProcessName = "cs2.exe", DisplayName = "CS2", Enabled = true });
                    bool saved = src.Save(tmpCfg);
                    AppConfig loaded = AppConfig.Load(tmpCfg);
                    bool cfgOk = saved && !loaded.AutoMonitorEnabled && loaded.BindDelaySeconds == 5 &&
                        loaded.AutoDemoteBgOnGame && loaded.Presets.Count == 1 && loaded.Presets[0].ProcessName == "cs2.exe" &&
                        loaded.BackgroundRules.Count == src.BackgroundRules.Count && loaded.RestoreOnExit;
                    if (cfgOk)
                    {
                        log(string.Format("[PASS] Config Persistence: JSON 往返一致（Preset={0}, BgRules={1}）",
                            loaded.Presets.Count, loaded.BackgroundRules.Count));
                    }
                    else
                    {
                        log("[FAIL] Config Persistence roundtrip failed.");
                        failures++;
                    }
                    File.WriteAllText(tmpCfg, "{\"Presets\":[null,{}, {\"ProcessName\":\" \"}],\"BackgroundRules\":[]}");
                    AppConfig partial = AppConfig.Load(tmpCfg);
                    if (partial.RestoreOnExit && partial.Presets.Count == 0 && partial.BackgroundRules.Count == 0)
                        log("[PASS] Config Recovery: 过滤空预设，保留空规则及默认退出还原设置");
                    else
                    {
                        log("[FAIL] Config Recovery: 配置缺省值或空项处理错误");
                        failures++;
                    }
                }
                finally
                {
                    if (File.Exists(tmpCfg)) File.Delete(tmpCfg);
                }
            }
            catch (Exception ex)
            {
                log("[FAIL] Exception: " + ex.ToString());
                failures++;
            }

            string summary = failures == 0 ? "[RESULT] ALL_TESTS_PASSED" : string.Format("[RESULT] FAILED ({0})", failures);
            log(summary);
            File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest_result.txt"), lines.ToArray());
            return failures == 0 ? 0 : 1;
        }
    }
}
