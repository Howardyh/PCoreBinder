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
                TestBadge(log);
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

            internal override ApplyResult Inspect(int pid, string name, bool readCpuSets)
            {
                LastName = name;
                Reads[pid]++;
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

        private static void TestMonitor(Action<string> log)
        {
            CpuTopologyService topology = new CpuTopologyService(new List<CoreInfo> {
                new CoreInfo { LogicalIndex = 0, CoreIndex = 0, CpuSetId = 10, EfficiencyClass = 1 },
                new CoreInfo { LogicalIndex = 1, CoreIndex = 0, CpuSetId = 11, EfficiencyClass = 1 },
                new CoreInfo { LogicalIndex = 2, CoreIndex = 1, CpuSetId = 12, EfficiencyClass = 0 }
            });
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
    }
}
