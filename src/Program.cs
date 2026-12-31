using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shell;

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
            if (config.LoadFailed) monitor.AddLog(LogLevel.Warning, config.LoadWarning);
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
                TrayHoverPopup.CaptureDemoScreenshot(Path.Combine(outDir, "05_tray_hover_popup.png"), true,
                    PowerPlanService.GetActivePowerPlan(), new List<string> { "反恐精英 2 (cs2.exe)", "eldenring.exe" });
                win.CaptureCloseHoverPreview(Path.Combine(outDir, "06_titlebar_close_hover.png"));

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
                    if (topo.ECoreMask != 0)
                    {
                        softAttempted = true;
                        ApplyResult conflict = guard.TryApplyToSelfForTest(topo.ECoreMask, topo.ECoreCpuSetIds, true);
                        ApplyResult unchanged = guard.InspectSelfForTest(true);
                        Check(conflict.Status == ApplyStatus.Failed && conflict.Message.Contains("冲突") &&
                            unchanged.Status == ApplyStatus.Success && unchanged.PreviousMask == topo.PCoreMask &&
                            AntiCheatGuard.SameCpuSets(unchanged.PreviousCpuSetIds, before.PreviousCpuSetIds),
                            "CPU Sets 无交集时应拒绝写入并保留原掩码及集合");
                        log("[PASS] CPU Sets Conflict: 硬掩码与目标无交集，已警告，回读两种设置均未改动");
                    }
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
                    TestConfigProtection(tmpCfg, log);
                }
                finally
                {
                    if (File.Exists(tmpCfg)) File.Delete(tmpCfg);
                    if (File.Exists(tmpCfg + ".bak")) File.Delete(tmpCfg + ".bak");
                }
                TestCircuit(selfPid, before.InstanceKey, log);
                TestMonitor(log);
                TestPowerPlan(log);
                TestEffectivePCoreLabels(topo, log);
                TestTrayPlacement(log);
                TestTrayIconRect(log);
                TestHoverCandidates(log);
                TestBadge(log);
                TestCaptionButtons(log);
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

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void TestConfigProtection(string path, Action<string> log)
        {
            const string broken = "{\"Presets\":[{\"ProcessName\":\"broken.exe\"}";
            File.WriteAllText(path, broken);
            AppConfig cfg = AppConfig.Load(path);
            Check(cfg.LoadFailed && !string.IsNullOrEmpty(cfg.LoadWarning) && !cfg.Save(path) &&
                File.ReadAllText(path) == broken && File.ReadAllText(path + ".bak") == broken, "损坏配置备份失败");
            log("[PASS] Config Backup: 损坏文件原样备份，加载失败会话禁止覆盖");
            File.Delete(path + ".bak");
            const string valid = "{\"Presets\":[{\"ProcessName\":\"dual.exe.exe\"}]}";
            File.WriteAllText(path, valid);
            using (FileStream locked = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                cfg = AppConfig.Load(path);
                Check(cfg.LoadFailed && !cfg.Save(path), "锁定配置时应禁止保存");
            }
            Check(!cfg.Save(path) && File.ReadAllText(path) == valid && AppConfig.Load(path).Presets.Count == 1,
                "锁解除后默认配置不能覆盖原配置");
            log("[PASS] Config Lock: 独占锁期间及解锁后原预设均保留，重新加载成功");
        }

        private static void TestCircuit(int pid, string key, Action<string> log)
        {
            AntiCheatGuard probe = new AntiCheatGuard();
            HashSet<int> live = new HashSet<int> { pid };
            ApplyResult denied = probe.Win32Failure(new ApplyResult { InstanceKey = key }, pid, "模拟访问", 5, false);
            probe.PruneExitedPids(live);
            Check(denied.Status == ApplyStatus.AccessDeniedNow &&
                probe.InspectSelfForTest(false).Status == ApplyStatus.CircuitBroken, "相同创建时间必须保持熔断");
            probe.Win32Failure(new ApplyResult { InstanceKey = probe.BuildInstanceKey(pid, 1) }, pid, "模拟旧实例", 5, false);
            probe.PruneExitedPids(live);
            Check(probe.CircuitBrokenCount == 0, "同 PID 不同创建时间应解除旧熔断");
            probe.Win32Failure(new ApplyResult(), pid, "模拟时间未知", 5, true);
            probe.PruneExitedPids(live);
            Check(probe.CircuitBrokenCount == 1, "时间未知必须保留熔断");
            probe.Win32Failure(new ApplyResult(), 0x7ffffffe, "模拟退出", 5, true);
            probe.PruneExitedPids(live);
            Check(probe.CircuitBrokenCount == 1, "已消失 PID 未清理");
            log("[PASS] Circuit Breaker: 错误 5 熔断，同实例及未知时间隔离，复用与退出释放");

            // 模拟还原时旧快照的 PID 已复用，打开新实例即被拒绝。
            probe = new AntiCheatGuard();
            ApplyResult stale = new ApplyResult { InstanceKey = probe.BuildInstanceKey(pid, 1) };
            denied = probe.Win32Failure(stale, pid, "打开进程", NativeMethods.ERROR_ACCESS_DENIED, true);
            Check(denied.Status == ApplyStatus.AccessDeniedNow && denied.InstanceKey == probe.BuildInstanceKey(pid, 0),
                "不能用旧快照的预期实例键标记新进程的熔断");
            for (int round = 0; round < 2; round++)
            {
                Dictionary<int, long> observed = probe.PruneExitedPids(live, live);
                Check(observed != null && observed.ContainsKey(pid) && probe.BuildInstanceKey(pid, observed[pid]) == key &&
                    probe.InspectSelfForTest(false).Status == ApplyStatus.CircuitBroken,
                    "共享快照中的新创建时间不能解开未知时间熔断");
            }
            log("[PASS] Denied Restore: 打开失败丢弃旧实例键，连续两轮快照仍按 PID 隔离");
        }

        // 除显式的自身测试外，所有绑定回归只操作下列内存快照。
        private sealed class ProbeGuard : AntiCheatGuard
        {
            internal readonly ulong[] Masks = { 0, 7, 7 };
            internal readonly uint[][] Sets = { null, new uint[0], new uint[0] };
            internal readonly int[] Reads = new int[3], Writes = new int[3];
            internal long Created = 1;
            internal string LastName;
            internal ulong? MaskAfterHardWrite;
            internal bool FailSoftWrite;
            internal int DeniedPid;

            internal override ApplyResult Inspect(int pid, string name, bool readCpuSets)
            {
                LastName = name;
                if (pid == DeniedPid && CircuitBrokenCount != 0)
                    return new ApplyResult { Status = ApplyStatus.CircuitBroken };
                Reads[pid]++;
                if (pid == DeniedPid)
                    return Win32Failure(new ApplyResult(), pid, "模拟悬浮回读", NativeMethods.ERROR_ACCESS_DENIED, true);
                return new ApplyResult { InstanceKey = BuildInstanceKey(pid, Created), PreviousMask = Masks[pid],
                    PreviousCpuSetIds = readCpuSets ? Sets[pid] : null, Status = ApplyStatus.Success };
            }

            public override ApplyResult TryApplyAffinity(int pid, string name, ulong target, uint[] ids,
                bool soft, bool skipForeground, string expectedKey)
            {
                ApplyResult result = Inspect(pid, name, soft);
                Check(expectedKey == result.InstanceKey, "不能向其他实例写入");
                if (soft && FailSoftWrite)
                    return new ApplyResult { Status = ApplyStatus.Failed, Message = "模拟软引导写入失败" };
                if (soft ? SameCpuSets(Sets[pid], ids) : Masks[pid] == target)
                    result.Status = ApplyStatus.AlreadyBound;
                else
                {
                    Writes[pid]++;
                    if (soft) Sets[pid] = ids;
                    else Masks[pid] = MaskAfterHardWrite ?? target;
                }
                result.AppliedMask = target;
                return result;
            }

            internal override ApplyResult RestoreCpuSets(int pid, string name, ulong mask, uint[] ids, string key)
            {
                return TryApplyAffinity(pid, name, mask, ids, true, false, key);
            }
        }

        private static void TestPowerPlan(Action<string> log)
        {
            PowerPlanInfo plan = PowerPlanService.GetActivePowerPlan();
            Check(plan.SchemeGuid != Guid.Empty && !string.IsNullOrWhiteSpace(plan.FriendlyName),
                "无法读取系统当前电源计划");
            PowerPlanInfo balanced = PowerPlanService.ResolvePlanMeta(new Guid("381b4222-f694-41f0-9685-ff5bb260df2e"), null);
            PowerPlanInfo high = PowerPlanService.ResolvePlanMeta(new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"), " ");
            PowerPlanInfo ultimate = PowerPlanService.ResolvePlanMeta(new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61"), "");
            PowerPlanInfo saver = PowerPlanService.ResolvePlanMeta(new Guid("a1841308-3541-4fab-bc81-f71556f20b4a"), null);
            Check(balanced.FriendlyName == "平衡" && balanced.BadgeKind == "accent" &&
                high.FriendlyName == "高性能" && high.BadgeKind == "accent" &&
                ultimate.FriendlyName == "卓越性能" && ultimate.BadgeKind == "pcore" &&
                saver.FriendlyName == "节能" && saver.BadgeKind == "shield", "标准计划名称或徽章兜底错误");
            Guid oem = Guid.NewGuid();
            Check(PowerPlanService.ResolvePlanMeta(oem, "OEM ultimate").BadgeKind == "pcore" &&
                PowerPlanService.ResolvePlanMeta(oem, "卓越模式").BadgeKind == "pcore" &&
                PowerPlanService.ResolvePlanMeta(oem, "OEM SAVER").BadgeKind == "shield" &&
                PowerPlanService.ResolvePlanMeta(oem, "自定义节能").BadgeKind == "shield" &&
                PowerPlanService.ResolvePlanMeta(oem, "游戏").BadgeKind == "accent", "自定义电源计划分类错误");
            log("[PASS] Power Plan: 当前计划只读查询、四种标准名称兜底与自定义徽章分类");
        }

        private static CpuTopologyService ProbeTopology()
        {
            return new CpuTopologyService(new List<CoreInfo> {
                new CoreInfo { LogicalIndex = 0, CoreIndex = 0, CpuSetId = 10, EfficiencyClass = 1 },
                new CoreInfo { LogicalIndex = 1, CoreIndex = 0, CpuSetId = 11, EfficiencyClass = 1 },
                new CoreInfo { LogicalIndex = 2, CoreIndex = 1, CpuSetId = 12, EfficiencyClass = 0 }
            });
        }

        private static void TestTrayPlacement(Action<string> log)
        {
            // 左侧副屏的负坐标，按 125% 缩放后的像素尺寸验证边缘与溢出面板。
            System.Drawing.Rectangle work = new System.Drawing.Rectangle(-1280, -100, 1280, 720);
            NativeMethods.POINT anchor = new NativeMethods.POINT { X = -8, Y = 640 };
            Point at = TrayHoverPopup.CalculatePosition(anchor, 385, 438, work, System.Drawing.Rectangle.Empty);
            Check(at.X == -385 && at.Y == 182, "托盘定位超出副屏工作区");
            foreach (int panelTop in new int[] { 400, -80, 170 })
            {
                System.Drawing.Rectangle panel = new System.Drawing.Rectangle(-280, panelTop, 240, 210);
                anchor.X = panel.Left + 10;
                anchor.Y = panel.Top + 10;
                at = TrayHoverPopup.CalculatePosition(anchor, 385, 438, work, panel);
                System.Drawing.Rectangle popup = new System.Drawing.Rectangle((int)at.X, (int)at.Y, 385, 438);
                Check(work.Contains(popup) && !popup.IntersectsWith(panel), "悬浮卡片遮挡溢出面板或越界");
            }
            TrayHoverPopup.HoverCard card = new TrayHoverPopup.HoverCard();
            card.UpdateContent(true, new PowerPlanInfo { FriendlyName = "平衡", BadgeKind = "accent" },
                new string[] { "a.exe", "b.exe", "c.exe", "d.exe", "e.exe", "f.exe", "g.exe", "h.exe" });
            Check(card.FitToHeight(280) < 5 && card.DesiredSize.Height <= 280 &&
                card.FitToHeight(720) == 5 && card.DesiredSize.Height > 280, "工作区缩放后卡片行数或高度异常");
            log("[PASS] Tray Placement: 副屏负坐标、面板避让及小工作区行数自适应");
        }

        private static void TestTrayIconRect(Action<string> log)
        {
            NativeMethods.RECT rect = new NativeMethods.RECT { Left = -40, Top = 10, Right = -16, Bottom = 34 };
            NativeMethods.POINT pt = new NativeMethods.POINT { X = -17, Y = 33 };
            Check(TrayService.IsPointInRect(pt, rect) &&
                TrayService.IsPointInRect(new NativeMethods.POINT { X = -40, Y = 10 }, rect), "图标内部误判为离开");
            pt.X++;
            Check(!TrayService.IsPointInRect(pt, rect), "右边界应排除");
            pt.X++;
            Check(!TrayService.IsPointInRect(pt, rect), "慢移 2px 到相邻图标应立即判外");
            pt.X = -17;
            pt.Y++;
            Check(!TrayService.IsPointInRect(pt, rect), "下边界应排除");
            Check(!TrayService.ShouldHideWithoutRect(pt, pt, 5000) && TrayService.ShouldHideWithoutRect(pt, pt, 5001) &&
                TrayService.ShouldHideWithoutRect(new NativeMethods.POINT { X = pt.X + 17, Y = pt.Y }, pt, 1),
                "无图标矩形时应在超出 16px 或 5 秒时隐藏");
            log("[PASS] Tray Icon Rect: 左上包含、右下排除，慢移 1 至 2 像素即判离开");
        }

        private static void TestHoverCandidates(Action<string> log)
        {
            CpuTopologyService topology = ProbeTopology();
            ProbeGuard guard = new ProbeGuard();
            AppConfig cfg = new AppConfig { BindDelaySeconds = 0 };
            PresetItem preset = new PresetItem { ProcessName = "game.exe" };
            cfg.Presets.Add(preset);
            ProcessMonitorService monitor = new ProcessMonitorService(topology, guard, cfg);
            ProcessMonitorService.ProcessIndex index = new ProcessMonitorService.ProcessIndex();
            index.Live.Add(1);
            index.ByName["game"] = new List<int> { 1 };
            guard.Masks[1] = topology.PCoreMask;
            monitor.RunMonitorCycle(index);
            Check(monitor.ActiveBoundGameCount == 0 && monitor.GetEffectivePCoreProcessLabels().Contains("game.exe"),
                "自动 AlreadyBound 测试前提失败");
            int reads = guard.Reads[1];
            preset.Enabled = false;
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0 && guard.Reads[1] == reads, "停用预设仍回读");
            cfg.Presets.Clear();
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0 && guard.Reads[1] == reads, "删除预设仍回读");
            cfg.Presets.Add(new PresetItem { ProcessName = "GAME.EXE" });
            cfg.AutoMonitorEnabled = false;
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0 && guard.Reads[1] == reads, "暂停后仍回读自动项");
            cfg.AutoMonitorEnabled = true;
            monitor.RunMonitorCycle(index);
            Check(monitor.GetEffectivePCoreProcessLabels().Contains("game.exe") && guard.Writes[1] == 0,
                "重新启用应恢复显示且不重复写入");
            cfg.Presets.Clear();
            Check(monitor.BindProcessToPCores(1, "game.exe").Status == ApplyStatus.AlreadyBound, "手动绑定测试前提失败");
            cfg.Presets.Add(new PresetItem { ProcessName = "game.exe" });
            monitor.RunMonitorCycle(index);
            cfg.AutoMonitorEnabled = false;
            Check(monitor.GetEffectivePCoreProcessLabels().Contains("game.exe"), "自动 AlreadyBound 覆盖了手动标记");
            Check(monitor.BindProcessToPCores(2, "other.exe").Status == ApplyStatus.Success, "手动快照测试前提失败");
            cfg.Presets.Clear();
            List<string> labels = monitor.GetEffectivePCoreProcessLabels();
            Check(labels.Contains("game.exe") && labels.Contains("other.exe"), "暂停后应保留手动项与已有快照");
            log("[PASS] Tray Rules: 停用、删除及暂停的自动无快照项零回读，重新启用及手动保留正常");

            guard.Created++;
            reads = guard.Reads[1];
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0 && guard.Reads[1] == reads + 1,
                "同名 PID 复用应仅校验一次且不展示");
            int trackedReads = guard.Reads[2];
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0 && guard.Reads[1] == reads + 1 &&
                guard.Reads[2] == trackedReads + 1 && monitor.ActiveBoundGameCount == 1,
                "复用后仍回读旧手动实例或误删还原快照");
            log("[PASS] Tray PID Reuse: 无快照手动实例失配后停止访问，已有快照不变");

            guard.DeniedPid = 2;
            int logs = monitor.Logs.Count;
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0 && monitor.Logs.Count == logs + 1 &&
                monitor.Logs[0].Level == LogLevel.Shield && monitor.Logs[0].Message.Contains("错误码 5"),
                "悬浮首次熔断缺少保护日志");
            reads = guard.Reads[2];
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0 && monitor.Logs.Count == logs + 1 &&
                guard.Reads[2] == reads, "熔断后重复记录或重新访问目标");
            log("[PASS] Tray Access Denied: 首次错误 5 写保护日志，后续熔断不重复记录");
        }

        private static void TestEffectivePCoreLabels(CpuTopologyService topology, Action<string> log)
        {
            ProbeGuard guard = new ProbeGuard();
            AppConfig cfg = new AppConfig { BindDelaySeconds = 0 };
            ProcessMonitorService monitor = new ProcessMonitorService(topology, guard, cfg);
            guard.Masks[1] = topology.PCoreMask;
            Check(monitor.BindProcessToPCores(1, "eldenring.exe").Status == ApplyStatus.AlreadyBound &&
                monitor.ActiveBoundGameCount == 0 && monitor.GetEffectivePCoreProcessLabels().Contains("eldenring.exe"),
                "无预设的手动 AlreadyBound 未显示");
            Check(Applied(monitor.RestoreProcessToAllCores(1, "eldenring.exe")), "手动还原全核失败");
            int reads = guard.Reads[1];
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0 && guard.Reads[1] == reads,
                "手动还原全核后仍回读目标");

            // 固定的混合拓扑保证在同构宿主上也能验证全核、小核与物理主线程的差异。
            topology = ProbeTopology();
            guard = new ProbeGuard();
            monitor = new ProcessMonitorService(topology, guard, cfg);
            PresetItem preset = new PresetItem { ProcessName = "cs2.exe", DisplayName = "反恐精英 2" };
            cfg.Presets.Add(preset);
            ProcessMonitorService.ProcessIndex index = new ProcessMonitorService.ProcessIndex { ForegroundPid = 3 };
            index.Live.UnionWith(new int[] { 1, 2 });
            index.ByName["cs2"] = new List<int> { 1, 2 };
            guard.Masks[2] = topology.PCoreMask;
            monitor.RunMonitorCycle(index);
            int first = guard.Reads[1], second = guard.Reads[2];
            List<string> labels = monitor.GetEffectivePCoreProcessLabels();
            Check(labels.Count == 1 && labels[0] == "反恐精英 2 (cs2.exe)" &&
                guard.Reads[1] == first + 1 && guard.Reads[2] == second + 1 &&
                guard.Writes[1] == 1 && guard.Writes[2] == 0, "同名去重、每 PID 一次只读校验或标签错误");
            guard.Masks[1] = topology.AllCoreMask;
            foreach (string display in new string[] { "CS2", " Cs2.EXE ", "" })
            {
                preset.DisplayName = display;
                labels = monitor.GetEffectivePCoreProcessLabels();
                Check(labels.Count == 1 && labels[0] == "cs2.exe", "预设 AlreadyBound 遗漏或标签重复括号");
            }
            guard.Masks[2] = topology.AllCoreMask;
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0, "外部改回全核后仍显示");
            guard.Masks[1] = topology.PCorePrimaryMask;
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 1, "未识别物理大核");
            guard.Created++;
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0 && monitor.ActiveBoundGameCount == 1,
                "PID 复用后误报或预览改变了还原快照");
            monitor.IsDemoMode = true;
            reads = guard.Reads[1] + guard.Reads[2];
            Check(monitor.GetEffectivePCoreProcessLabels().Contains("cs2.exe") &&
                guard.Reads[1] + guard.Reads[2] == reads, "演示模式应只读取预设状态");
            log("[PASS] Tray Labels: 预设与手动 AlreadyBound、同名去重、外部调整、还原和 PID 复用");

            guard = new ProbeGuard();
            cfg = new AppConfig { UseSoftCpuSets = true };
            monitor = new ProcessMonitorService(topology, guard, cfg);
            cfg.BackgroundRules.Add(new BackgroundRuleItem { ProcessName = "helper.exe" });
            index.ByName["helper"] = new List<int> { 2 };
            Check(monitor.ProcessBackgroundRules(index, true, false) == 1, "小核测试快照建立失败");
            Check(monitor.BindProcessToPCores(1, "eldenring.exe").Status == ApplyStatus.Success, "手动软引导失败");
            cfg.UseSoftCpuSets = false;
            reads = guard.Reads[2];
            Check(monitor.GetEffectivePCoreProcessLabels().Contains("eldenring.exe"), "未按原绑定模式回读软引导");
            guard.Sets[1] = topology.PCorePrimaryCpuSetIds;
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 1, "软引导未识别物理大核");
            guard.Masks[1] = 2;
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0, "硬掩码与实际 CPU Sets 冲突时误报");
            guard.Masks[1] = topology.AllCoreMask;
            guard.Sets[1] = new uint[0];
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0 && guard.Reads[2] == reads,
                "CPU Sets 已清空仍显示，或预览访问了小核目标");
            guard = new ProbeGuard();
            cfg.UseSoftCpuSets = true;
            cfg.AutoMonitorEnabled = false;
            monitor = new ProcessMonitorService(topology, guard, cfg);
            guard.Sets[1] = topology.PCoreCpuSetIds;
            Check(monitor.BindProcessToPCores(1, "helper.exe").Status == ApplyStatus.AlreadyBound,
                "软引导 AlreadyBound 测试前提失败");
            cfg.UseSoftCpuSets = false;
            Check(monitor.GetEffectivePCoreProcessLabels().Contains("helper.exe"), "无快照时丢失原软引导策略");
            reads = guard.Reads[1];
            index.ByName.Clear();
            index.ByName["other"] = new List<int> { 1 };
            monitor.RunMonitorCycle(index);
            Check(monitor.GetEffectivePCoreProcessLabels().Count == 0 && guard.Reads[1] == reads,
                "无快照 PID 已改属其他映像，不能再访问原目标");
            log("[PASS] Tray CPU Sets: 只回读大核候选，校验实际集合、硬掩码交集与外部清空");
        }

        private static void TestMonitor(Action<string> log)
        {
            CpuTopologyService topology = ProbeTopology();
            uint[] p = topology.PCoreCpuSetIds, primary = topology.PCorePrimaryCpuSetIds, e = topology.ECoreCpuSetIds;
            Check(ProcessMonitorService.ClassifyCpuSets(new uint[] { 11, 10 }, p, primary, e) == AffinityKind.PCoreOnly &&
                ProcessMonitorService.ClassifyCpuSets(primary, p, primary, e) == AffinityKind.PCorePrimary &&
                ProcessMonitorService.ClassifyCpuSets(e, p, primary, e) == AffinityKind.ECoreOnly &&
                ProcessMonitorService.ClassifyCpuSets(new uint[0], p, primary, e) == AffinityKind.Unknown,
                "CPU Sets 分类不正确");
            log("[PASS] CPU Sets Classification: 全大核、物理主线程、小核与空集合独立识别");

            const string game = "dual.exe.exe", bg = "helper.exe";
            AppConfig cfg = new AppConfig { BindDelaySeconds = 0, AutoMonitorEnabled = false };
            PresetItem preset = new PresetItem { ProcessName = game };
            BackgroundRuleItem rule = new BackgroundRuleItem { ProcessName = bg };
            cfg.Presets.Add(preset);
            cfg.BackgroundRules.Add(rule);
            ProcessMonitorService.ProcessIndex index = new ProcessMonitorService.ProcessIndex { ForegroundPid = 3 };
            index.Live.UnionWith(new int[] { 1, 2 });
            index.ByName["dual.exe"] = new List<int> { 1 };
            index.ByName["helper"] = new List<int> { 2 };
            ProbeGuard guard = new ProbeGuard();
            ProcessMonitorService monitor = new ProcessMonitorService(topology, guard, cfg);
            monitor.RunMonitorCycle(index);
            cfg.AutoMonitorEnabled = true;
            preset.Enabled = false;
            monitor.RunMonitorCycle(index);
            Check(preset.RuntimePid == 1 && rule.RuntimeCount == 1 && guard.Reads[1] + guard.Reads[2] == 0,
                "停用的目标不应请求句柄");
            preset.Enabled = true;
            monitor.RunMonitorCycle(index);
            Check(guard.LastName == game && AntiCheatGuard.EnsureExeSuffix(game) == game &&
                AntiCheatGuard.NormalizeProcessName(game) == "dual.exe", "文件名被重复截断");
            log("[PASS] Executable Name: dual.exe.exe 从匹配到守卫保留完整文件名");
            cfg.AutoDemoteBgOnGame = true;
            rule.Enabled = false;
            monitor.RunMonitorCycle(index);
            Check(guard.Reads[2] == 0, "后台联动关闭或规则未启用时不应读取目标");
            log("[PASS] Passive Scan: 暂停、停用预设、未联动与禁用规则均只统计存在状态");

            guard.Masks[1] = 7;
            monitor.RunMonitorCycle(index);
            monitor.RunMonitorCycle(index);
            Check(guard.Writes[1] == 1 && guard.Masks[1] == 7 && preset.RuntimeStatusKind != "pcore", "巡检覆盖了外部调整");
            monitor.BindProcessToPCores(1, game);
            Check(guard.Writes[1] == 2 && guard.Masks[1] == 3, "手动重绑未生效");
            cfg.PrimaryThreadsOnly = true;
            monitor.RunMonitorCycle(index);
            Check(guard.Masks[1] == 1, "主线程策略切换未生效");
            cfg.UseSoftCpuSets = true;
            monitor.RunMonitorCycle(index);
            Check(guard.Masks[1] == 7 && AntiCheatGuard.SameCpuSets(guard.Sets[1], primary), "切换软引导未恢复旧掩码");
            guard.Sets[1] = new uint[0];
            monitor.RunMonitorCycle(index);
            Check(guard.Sets[1].Length == 0, "软引导重复覆写");
            guard.Created++;
            monitor.RunMonitorCycle(index);
            Check(AntiCheatGuard.SameCpuSets(guard.Sets[1], primary), "新实例未自动绑定");
            log("[PASS] Bind Once: 不覆写外部调整，手动重绑、两项策略变更及新实例均生效");

            guard = new ProbeGuard();
            monitor = new ProcessMonitorService(topology, guard, cfg);
            guard.Masks[1] = 4;
            guard.Sets[1] = primary;
            monitor.RunMonitorCycle(index);
            Check(guard.Writes[1] == 0 && preset.RuntimeStatusKind == "error" && monitor.Logs.Count > 0 &&
                monitor.Logs[0].Level == LogLevel.Warning, "已有相同 CPU Sets 时硬掩码冲突未报告");
            log("[PASS] Monitor Conflict: 已有同一集合仍正确报告硬掩码冲突");

            cfg.UseSoftCpuSets = cfg.PrimaryThreadsOnly = false;
            rule.Enabled = true;
            guard = new ProbeGuard();
            monitor = new ProcessMonitorService(topology, guard, cfg);
            guard.Masks[2] = 3;
            Check(monitor.BindProcessToPCores(2, bg).Status == ApplyStatus.AlreadyBound, "应已处于大核");
            monitor.RunMonitorCycle(index);
            Check(guard.Writes[2] == 0 && guard.Masks[2] == 3, "后台大核覆盖丢失");
            guard = new ProbeGuard();
            monitor = new ProcessMonitorService(topology, guard, cfg);
            Check(monitor.RestoreProcessToAllCores(2, bg).Status == ApplyStatus.AlreadyBound, "应已处于全核");
            monitor.RunMonitorCycle(index);
            Check(guard.Writes[2] == 0 && guard.Masks[2] == 7, "全核覆盖丢失");
            log("[PASS] Manual Override: 无跟踪记录且 AlreadyBound 时保留手动大核及全核");
            cfg.Presets.Add(new PresetItem { ProcessName = bg });
            monitor.RunMonitorCycle(index);
            Check(guard.Masks[2] == 3, "后台豁免错误延续到预设游戏");
            monitor.RestoreProcessToAllCores(2, bg);
            monitor.RunMonitorCycle(index);
            Check(guard.Masks[2] == 7, "游戏手动还原后重复绑定");
            log("[PASS] Restore Roles: 后台还原不影响转为游戏，游戏还原本次生效");

            cfg.Presets.RemoveAt(1);
            guard = new ProbeGuard();
            monitor = new ProcessMonitorService(topology, guard, cfg);
            guard.Masks[1] = 3;
            monitor.RunMonitorCycle(index);
            guard.Masks[1] = 7;
            monitor.RunMonitorCycle(index);
            Check(guard.Writes[1] == 0 && guard.Masks[1] == 7 && guard.Masks[2] == 4, "已命中策略的预设被重复绑定");
            Check(monitor.RestoreDemotedBackground() == 1 && guard.Masks[2] == 7, "后台快照未还原");
            cfg.Presets.Add(new PresetItem { ProcessName = bg });
            monitor.RunMonitorCycle(index);
            Check(guard.Masks[2] == 3, "后台快照豁免影响新游戏预设");
            log("[PASS] Existing Target: 首轮已命中时不重复绑定，后台快照还原后可转游戏");
            cfg.AutoMonitorEnabled = false;
            int calls = guard.Reads[1] + guard.Reads[2];
            monitor.RunMonitorCycle(index);
            Check(guard.Reads[1] + guard.Reads[2] == calls && guard.Masks[2] == 3, "暂停时巡检访问了已托管目标");
            monitor.RunMonitorCycle(index, true);
            Check(guard.Masks[2] == 7 && monitor.ActiveBoundGameCount == 0, "主动停用未还原已托管目标");
            log("[PASS] Pause and Release: 暂停巡检零访问，主动停用按快照收尾");

            TestModeTransitions(topology, log);
            TestReusedSnapshot(topology, log);
            TestUnmappedCpuSets(topology, log);
        }

        private static void TestModeTransitions(CpuTopologyService topology, Action<string> log)
        {
            const string exe = "helper.exe";
            ProcessMonitorService.ProcessIndex index = new ProcessMonitorService.ProcessIndex { ForegroundPid = 3 };
            index.Live.Add(1);
            index.ByName["helper"] = new List<int> { 1 };
            AppConfig cfg = new AppConfig { BindDelaySeconds = 0 };
            cfg.BackgroundRules.Add(new BackgroundRuleItem { ProcessName = exe });
            // 第二轮模拟刚还原全核，外部程序随即重新施加互斥的硬限制。
            foreach (bool changed in new bool[] { false, true })
            {
                ProbeGuard probe = new ProbeGuard();
                ProcessMonitorService monitor = new ProcessMonitorService(topology, probe, cfg);
                cfg.UseSoftCpuSets = false;
                Check(monitor.ProcessBackgroundRules(index, true, false) == 1 && probe.Masks[1] == topology.ECoreMask,
                    "手动压小核未建立硬绑定快照");
                cfg.UseSoftCpuSets = true;
                if (changed) probe.MaskAfterHardWrite = topology.ECoreMask;
                ApplyResult result = monitor.BindProcessToPCores(1, exe);
                if (changed)
                    Check(result.Status == ApplyStatus.Failed && result.Message.Contains("冲突") &&
                        probe.Writes[1] == 2 && probe.Sets[1].Length == 0 && monitor.ActiveBoundGameCount == 0,
                        "还原后未二次核对硬掩码");
                else
                    Check(result.Status == ApplyStatus.Success && probe.Masks[1] == topology.AllCoreMask &&
                        AntiCheatGuard.SameCpuSets(probe.Sets[1], topology.PCoreCpuSetIds) &&
                        monitor.ActiveDemotedBgCount == 0 && monitor.ActiveBoundGameCount == 1,
                        "本程序的硬压小核阻断了软引导大核");
            }
            log("[PASS] Hard to Soft: 手动压小核后可切软引导大核，还原后再次校验硬掩码");

            cfg.Presets.Add(new PresetItem { ProcessName = exe });
            cfg.UseSoftCpuSets = false;
            ProbeGuard guard = new ProbeGuard();
            ProcessMonitorService service = new ProcessMonitorService(topology, guard, cfg);
            service.RunMonitorCycle(index);
            Check(guard.Masks[1] == topology.PCoreMask, "预设首次绑定失败");
            cfg.UseSoftCpuSets = true;
            guard.FailSoftWrite = true;
            service.RunMonitorCycle(index);
            Check(guard.Masks[1] == topology.AllCoreMask && service.ActiveBoundGameCount == 0 &&
                service.Logs[0].Message == "模拟软引导写入失败", "未走到还原后的替换失败路径");
            cfg.UseSoftCpuSets = false;
            service.RunMonitorCycle(index);
            Check(guard.Writes[1] == 3 && guard.Masks[1] == topology.PCoreMask && service.ActiveBoundGameCount == 1,
                "切回硬模式时沿用了已还原的绑定策略");
            log("[PASS] Policy Retry: 旧快照还原后替换失败，切回原策略仍能重绑");
        }

        private static void TestReusedSnapshot(CpuTopologyService topology, Action<string> log)
        {
            foreach (bool renamed in new bool[] { true, false })
            {
                ProbeGuard guard = new ProbeGuard();
                AppConfig cfg = new AppConfig { AutoMonitorEnabled = false };
                ProcessMonitorService monitor = new ProcessMonitorService(topology, guard, cfg);
                ProcessMonitorService.ProcessIndex index = new ProcessMonitorService.ProcessIndex();
                index.Live.Add(1);
                index.ByName["game"] = new List<int> { 1 };
                Check(monitor.BindProcessToPCores(1, "game.exe").Status == ApplyStatus.Success, "未建立游戏快照");
                int reads = guard.Reads[1];
                monitor.RunMonitorCycle(index);
                Check(monitor.ActiveBoundGameCount == 1, "时间未知不能丢弃同名进程的快照");
                if (renamed)
                {
                    index.ByName.Clear();
                    index.ByName["other"] = new List<int> { 1 };
                }
                else
                    index.CreationTimes = new Dictionary<int, long> { { 1, ++guard.Created } };
                monitor.RunMonitorCycle(index);
                Check(monitor.ActiveBoundGameCount == 0 && monitor.RestoreAllTrackedProcesses() == 0 &&
                    guard.Reads[1] == reads && guard.Writes[1] == 1, "PID 复用后未无句柄清除旧游戏快照");
            }
            log("[PASS] Snapshot Reuse: 暂停时按异名或新创建时间清理旧快照，零目标访问");
        }

        private static void TestUnmappedCpuSets(CpuTopologyService topology, Action<string> log)
        {
            RunningProcessInfo info = new RunningProcessInfo { AffinityMask = topology.ECoreMask };
            ProcessMonitorService monitor = new ProcessMonitorService(new CpuTopologyService(new List<CoreInfo>()),
                new ProbeGuard(), new AppConfig());
            monitor.DescribeCpuSets(info, topology.PCoreCpuSetIds);
            Check(info.Kind == AffinityKind.Custom && info.StatusText == "自定义 CPU Sets", "空拓扑误报冲突");
            monitor = new ProcessMonitorService(topology, new ProbeGuard(), new AppConfig());
            monitor.DescribeCpuSets(info, new uint[] { 99 });
            Check(info.StatusText == "自定义 CPU Sets", "未知 ID 误报冲突");
            monitor.DescribeCpuSets(info, new uint[] { 10, 99 });
            Check(info.StatusText == "自定义 CPU Sets", "部分映射误报冲突");
            monitor.DescribeCpuSets(info, topology.PCoreCpuSetIds);
            Check(info.StatusText == "CPU Sets 冲突", "有效且无交集的集合应报告冲突");
            log("[PASS] Set Mapping: 空拓扑及不完整映射保留自定义，完整映射仍识别冲突");
        }

        private static void TestBadge(Action<string> log)
        {
            System.Windows.Controls.Border badge = WinUiControls.CreateBadge("未运行", "idle");
            System.Windows.Controls.TextBlock label = (System.Windows.Controls.TextBlock)badge.Child;
            System.Windows.Media.Brush previous = badge.Background;
            WinUiControls.UpdateBadge(badge, "运行中", "pcore");
            Check(badge.Child == label && label.Text == "运行中" && badge.Background != previous,
                "状态徽章未原地更新");
            log("[PASS] Badge Update: 状态文字与配色原地更新，子控件引用不变");
        }

        private static Border CaptionBorder(Button button)
        {
            button.ApplyTemplate();
            return (Border)button.Template.FindName("RootBorder", button);
        }

        private static System.Windows.Shapes.Path CaptionIcon(Button button)
        {
            Canvas canvas = (Canvas)button.Content;
            Check(canvas.Width == 10 && canvas.Height == 10, "标题栏图标尺寸错误");
            return (System.Windows.Shapes.Path)canvas.Children[0];
        }

        private static void CheckCaptionColors(Button button, string background, string foreground)
        {
            Check(button.Background.ToString() == background && button.Foreground.ToString() == foreground &&
                CaptionBorder(button).Background == button.Background && CaptionIcon(button).Stroke == button.Foreground,
                "标题栏按钮或图标配色错误 " + button.ToolTip + " " + button.Background + " / " + button.Foreground);
        }

        private static void TestCaptionTriggers(Button button, bool close)
        {
            Check(button.ReadLocalValue(Control.ForegroundProperty) == DependencyProperty.UnsetValue &&
                button.ReadLocalValue(Control.BackgroundProperty) == DependencyProperty.UnsetValue,
                "标题栏按钮本地颜色覆盖样式");
            // 仅在无 HWND 的测试控件上设置 WPF 的只读输入状态，验证真实 Trigger 和模板绑定。
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.NonPublic;
            DependencyPropertyKey hover = (DependencyPropertyKey)typeof(UIElement)
                .GetField("IsMouseOverPropertyKey", flags).GetValue(null);
            DependencyPropertyKey press = (DependencyPropertyKey)typeof(ButtonBase)
                .GetField("IsPressedPropertyKey", flags).GetValue(null);
            try
            {
                button.SetValue(hover, true);
                CheckCaptionColors(button, close ? "#FFC42B1C" : "#0F000000", close ? "#FFFFFFFF" : "#E4000000");
                button.SetValue(press, true);
                CheckCaptionColors(button, close ? "#FFB2271A" : "#19000000", close ? "#FFFFFFFF" : "#9E000000");
                button.ClearValue(hover);
                CheckCaptionColors(button, close ? "#FFB2271A" : "#19000000", close ? "#FFFFFFFF" : "#9E000000");
            }
            finally
            {
                button.ClearValue(press);
                button.ClearValue(hover);
            }
        }

        private static void TestCaptionButtons(Action<string> log)
        {
            CpuTopologyService topology = new CpuTopologyService();
            AntiCheatGuard guard = new AntiCheatGuard();
            AppConfig config = AppConfig.CreateDefault();
            ProcessMonitorService monitor = new ProcessMonitorService(topology, guard, config);
            monitor.IsDemoMode = true;
            using (MainWindow win = new MainWindow(topology, guard, config, monitor, null, false, true))
            {
                Border frame = (Border)win.Content;
                Grid outer = (Grid)frame.Child;
                Grid bar = (Grid)outer.Children[0];
                StackPanel right = (StackPanel)bar.Children[1];
                StackPanel buttons = (StackPanel)((Viewbox)right.Children[1]).Child;
                WindowChrome chrome = WindowChrome.GetWindowChrome(win);
                WindowState original = win.WindowState;
                try
                {
                    // 直接排列客户区，不创建窗口句柄，也不启动托盘或巡检。
                    Size size = new Size(win.Width, win.Height);
                    frame.Measure(size);
                    frame.Arrange(new Rect(size));
                    frame.UpdateLayout();
                    Check(outer.RowDefinitions[0].Height == new GridLength(36) && bar.ActualHeight == 36 &&
                        chrome.CaptionHeight == 36 && !chrome.UseAeroCaptionButtons, "标题栏行高或 WindowChrome 配置错误");
                    string[] tips = { "最小化", "最大化", "关闭" };
                    CaptionButtonKind[] kinds = { CaptionButtonKind.Minimize, CaptionButtonKind.Maximize, CaptionButtonKind.Close };
                    Thickness zero = new Thickness(0);
                    for (int i = 0; i < 3; i++)
                    {
                        Button button = (Button)buttons.Children[i];
                        Border root = CaptionBorder(button);
                        Point origin = button.TranslatePoint(new Point(), frame);
                        Point end = button.TranslatePoint(new Point(button.ActualWidth, button.ActualHeight), frame);
                        Check(button.Width == 46 && button.Height == 36 && button.Margin == zero &&
                            button.Padding == zero && button.BorderThickness == zero && !button.Focusable &&
                            button.UseLayoutRounding && button.SnapsToDevicePixels && WindowChrome.GetIsHitTestVisibleInChrome(button) &&
                            root.Width == 46 && root.Height == 36 && root.UseLayoutRounding && root.SnapsToDevicePixels &&
                            root.BorderThickness == zero && (origin - new Point(size.Width - 138 + i * 46, 0)).Length < 0.001 &&
                            (end - origin - new Vector(46, 36)).Length < 0.001 &&
                            object.Equals(button.ToolTip, tips[i]), "标题栏按钮尺寸、贴边或提示错误 " + tips[i] + " " + origin);
                        CornerRadius radius = i == 2 ? new CornerRadius(0, 8, 0, 0) : new CornerRadius(0);
                        Check(root.CornerRadius == radius, "普通窗口按钮圆角错误");
                        CheckCaptionColors(button, Brushes.Transparent.ToString(), "#E4000000");
                        TestCaptionTriggers(button, i == 2);
                        WinUiControls.UpdateCaptionButtonVisual(button, kinds[i], radius, false);
                        CheckCaptionColors(button, Brushes.Transparent.ToString(), "#60000000");
                        TestCaptionTriggers(button, i == 2);
                        CheckCaptionColors(button, Brushes.Transparent.ToString(), "#60000000");
                        WinUiControls.UpdateCaptionButtonVisual(button, kinds[i], radius, true);
                        CheckCaptionColors(button, Brushes.Transparent.ToString(), "#E4000000");
                    }

                    Button max = (Button)buttons.Children[1];
                    Button close = (Button)buttons.Children[2];
                    Check(CaptionIcon(max).Data is RectangleGeometry, "最大化图标错误");
                    max.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    win.UpdateWindowChromeState();
                    Check(win.WindowState == WindowState.Maximized && frame.CornerRadius == new CornerRadius(0) &&
                        CaptionBorder(close).CornerRadius == new CornerRadius(0) && object.Equals(max.ToolTip, "向下还原") &&
                        CaptionIcon(max).Data is GeometryGroup && ((GeometryGroup)CaptionIcon(max).Data).Children.Count == 2,
                        "最大化后还原图标、提示或直角错误");
                    max.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    win.UpdateWindowChromeState();
                    Check(win.WindowState == WindowState.Normal && frame.Margin == zero && frame.CornerRadius == new CornerRadius(8) &&
                        CaptionBorder(close).CornerRadius == new CornerRadius(0, 8, 0, 0) && object.Equals(max.ToolTip, "最大化") &&
                        CaptionIcon(max).Data is RectangleGeometry, "还原后最大化图标、提示或圆角错误");
                }
                finally
                {
                    win.WindowState = original;
                    win.UpdateWindowChromeState();
                    win.Close();
                }
            }
            log("[PASS] Caption Buttons: 46×36 贴边、窗口状态和圆角、矢量图标、焦点及悬停/按下配色");
        }
    }
}
