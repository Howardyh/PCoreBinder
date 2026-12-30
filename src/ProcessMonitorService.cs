using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Windows.Threading;

namespace PCoreBinder
{
    public enum LogLevel
    {
        Info = 0,
        Success = 1,
        Warning = 2,
        Shield = 3
    }

    public class LogEntry
    {
        public string TimeText { get; set; }
        public LogLevel Level { get; set; }
        public string Message { get; set; }
    }

    public class RunningProcessInfo
    {
        public int Pid { get; set; }
        public string InstanceKey { get; set; }
        public string ProcessName { get; set; } // 带 .exe
        public string BaseName { get; set; }    // 无 .exe
        public string WindowTitle { get; set; }
        public bool HasVisibleWindow { get; set; }
        public ulong AffinityMask { get; set; }
        public AffinityKind Kind { get; set; }
        public string StatusText { get; set; }
        public bool IsProtected { get; set; }
        public bool IsCircuitBroken { get; set; }
        public bool IsPreset { get; set; }
    }

    internal class SavedMaskRecord
    {
        public int Pid { get; set; }
        public string ProcessName { get; set; }
        public string InstanceKey { get; set; }
        public ulong OriginalMask { get; set; }
        // null 表示硬掩码快照，空数组表示原先没有指定默认 CPU Sets。
        public uint[] OriginalCpuSetIds { get; set; }
        public bool Background { get; set; }
        public bool Automatic { get; set; }
    }

    public class ProcessMonitorService
    {
        private readonly CpuTopologyService _topology;
        private readonly AntiCheatGuard _guard;
        private readonly AppConfig _config;
        private readonly int _currentSessionId;
        private readonly int _selfPid;

        private DispatcherTimer _timer;
        private bool _isDemoMode;

        private readonly Dictionary<string, DateTime> _firstSeenUtc = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        // 每个实例只保留第一次成功改动前的快照，手动操作优先于自动联动。
        private readonly Dictionary<int, SavedMaskRecord> _tracked = new Dictionary<int, SavedMaskRecord>();
        // PID 只作索引；仅相同创建时间的实例可享受手动还原豁免。
        private readonly Dictionary<int, string> _manualRestores = new Dictionary<int, string>();
        private readonly List<LogEntry> _logs = new List<LogEntry>();
        private bool _suspendAutoDemotion;
        private bool _autoDemotionActive;

        public event Action<LogEntry> LogAdded;
        public event Action StateUpdated;
        public event Action<string, string> SilentOrBalloonNotify;

        public List<LogEntry> Logs { get { return _logs; } }
        public int ActiveBoundGameCount { get { return _tracked.Values.Count(delegate(SavedMaskRecord r) { return !r.Background; }); } }
        public int ActiveDemotedBgCount { get { return _tracked.Values.Count(delegate(SavedMaskRecord r) { return r.Background; }); } }
        public int ShieldSkippedCount { get { return _guard.CircuitBrokenCount; } }

        public bool IsDemoMode
        {
            get { return _isDemoMode; }
            set { _isDemoMode = value; }
        }

        public ProcessMonitorService(CpuTopologyService topology, AntiCheatGuard guard, AppConfig config)
        {
            _topology = topology;
            _guard = guard;
            _config = config;
            using (Process self = Process.GetCurrentProcess())
            {
                _selfPid = self.Id;
                _currentSessionId = self.SessionId;
            }
        }

        public void StartTimer()
        {
            if (_timer != null)
            {
                return;
            }
            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(3);
            _timer.Tick += delegate
            {
                RunMonitorCycle();
            };
            _timer.Start();
            AddLog(LogLevel.Info, "后台轻量巡检引擎已启动（间隔 3 秒，按进程名匹配规则）");
        }

        public void StopTimer()
        {
            if (_timer != null)
            {
                _timer.Stop();
                _timer = null;
            }
        }

        public void AddLog(LogLevel level, string message)
        {
            LogEntry entry = new LogEntry();
            entry.TimeText = DateTime.Now.ToString("HH:mm:ss");
            entry.Level = level;
            entry.Message = message;

            _logs.Insert(0, entry);
            if (_logs.Count > 200)
            {
                _logs.RemoveAt(_logs.Count - 1);
            }

            if (LogAdded != null)
            {
                LogAdded(entry);
            }
        }

        public void ClearLogs()
        {
            _logs.Clear();
            AddLog(LogLevel.Info, "日志已清空");
        }

        private sealed class ProcessIndex
        {
            internal readonly HashSet<int> Live = new HashSet<int>();
            internal readonly Dictionary<string, List<int>> ByName =
                new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);

            internal IEnumerable<int> Find(string name)
            {
                List<int> matches;
                if (ByName.TryGetValue(name, out matches)) return matches;
                return Enumerable.Empty<int>();
            }
        }

        // 每轮共用一次名称/会话快照，避免逐条 GetProcessesByName 反复遍历整张进程表。
        private ProcessIndex ReadIndex()
        {
            Process[] procs = null;
            ProcessIndex index = new ProcessIndex();
            try
            {
                procs = Process.GetProcesses();
                foreach (Process process in procs)
                {
                    int pid = process.Id;
                    index.Live.Add(pid);
                    if (pid <= 4 || pid == _selfPid || _currentSessionId <= 0 ||
                        GetSessionIdSafe(process) != _currentSessionId) continue;
                    string name;
                    try { name = process.ProcessName; }
                    catch (InvalidOperationException) { continue; }
                    if (_guard.IsProtectedName(name)) continue;
                    List<int> ids;
                    if (!index.ByName.TryGetValue(name, out ids))
                    {
                        ids = new List<int>();
                        index.ByName.Add(name, ids);
                    }
                    ids.Add(pid);
                }
            }
            catch (Exception ex)
            {
                AddLog(LogLevel.Warning, "读取进程列表失败，保留快照：" + ex.Message);
                return null;
            }
            finally
            {
                DisposeProcessArray(procs);
            }

            if (!index.Live.Contains(_selfPid)) return null;
            _guard.PruneExitedPids(index.Live);
            foreach (int pid in new List<int>(_tracked.Keys))
            {
                if (!index.Live.Contains(pid)) _tracked.Remove(pid);
            }
            return index;
        }

        private static bool Succeeded(ApplyResult result)
        {
            return result.Status == ApplyStatus.Success || result.Status == ApplyStatus.AlreadyBound;
        }

        private static bool Shielded(ApplyResult result)
        {
            return result.Status == ApplyStatus.AccessDeniedNow || result.Status == ApplyStatus.CircuitBroken ||
                result.Status == ApplyStatus.BlockedBlacklist;
        }

        private void ReportFailure(ApplyResult result, bool manual)
        {
            if (manual || result.Status == ApplyStatus.AccessDeniedNow || result.Status == ApplyStatus.Failed)
                AddLog(Shielded(result) ? LogLevel.Shield : LogLevel.Warning, result.Message);
        }

        private ApplyResult Inspect(int pid, string name)
        {
            SavedMaskRecord saved;
            bool tracked = _tracked.TryGetValue(pid, out saved);
            ApplyResult state = _guard.Inspect(pid, name, _config.UseSoftCpuSets ||
                (tracked && saved.OriginalCpuSetIds != null));
            if (tracked && state.Status == ApplyStatus.Success && saved.InstanceKey != state.InstanceKey)
                _tracked.Remove(pid);
            string restored;
            if (state.Status == ApplyStatus.Success && _manualRestores.TryGetValue(pid, out restored) &&
                restored != state.InstanceKey) _manualRestores.Remove(pid);
            return state;
        }

        private bool IsTarget(ApplyResult state, bool background, bool soft)
        {
            if (soft)
            {
                uint[] ids = background ? _topology.ECoreCpuSetIds :
                    _topology.GetEffectivePCoreCpuSetIds(_config.PrimaryThreadsOnly);
                return ids != null && ids.Length > 0 && AntiCheatGuard.SameCpuSets(state.PreviousCpuSetIds, ids);
            }
            ulong target = background ? _topology.ECoreMask : _topology.GetEffectivePCoreMask(_config.PrimaryThreadsOnly);
            return target != 0 && state.PreviousMask == target;
        }

        private ApplyResult RestoreRecord(SavedMaskRecord record)
        {
            ApplyResult result = _guard.TryApplyAffinity(record.Pid, record.ProcessName, record.OriginalMask,
                record.OriginalCpuSetIds, record.OriginalCpuSetIds != null, false, record.InstanceKey);
            // 失败的快照留给用户再次还原，错误 5 的实例由守卫拦截，不会再次打开。
            if (Succeeded(result) || result.Status == ApplyStatus.ProcessExited)
                _tracked.Remove(record.Pid);
            return result;
        }

        private ApplyResult ApplyTracked(int pid, string name, ApplyResult state, bool background, bool automatic)
        {
            if (state.Status != ApplyStatus.Success) return state;
            ulong target = background ? _topology.ECoreMask : _topology.GetEffectivePCoreMask(_config.PrimaryThreadsOnly);
            uint[] ids = background ? _topology.ECoreCpuSetIds : _topology.GetEffectivePCoreCpuSetIds(_config.PrimaryThreadsOnly);
            bool soft = _config.UseSoftCpuSets;
            if (target == 0 || (soft && (ids == null || ids.Length == 0)))
                return new ApplyResult { Status = ApplyStatus.Failed, Message = "目标核心不可用，已跳过" };

            SavedMaskRecord record;
            if (_tracked.TryGetValue(pid, out record))
            {
                if (background && !record.Background)
                    return new ApplyResult { Status = ApplyStatus.BlockedBlacklist, Message = "已绑定大核的进程豁免" };

                if (record.Background == background && !record.Automatic)
                {
                    if (automatic && background)
                        return new ApplyResult { Status = ApplyStatus.BlockedBlacklist, Message = "保留手动压制配置" };
                    automatic = false;
                }

                // 转为游戏或切换软/硬模式时先还原旧机制，避免两套约束叠加。
                if (record.Background != background || (record.OriginalCpuSetIds != null) != soft)
                {
                    ApplyResult restored = RestoreRecord(record);
                    if (!Succeeded(restored)) return restored;
                    state = Inspect(pid, name);
                    if (state.Status != ApplyStatus.Success) return state;
                    if (state.InstanceKey != record.InstanceKey)
                        return new ApplyResult { Status = ApplyStatus.ProcessExited, Message = "原进程已退出" };
                    record = null;
                }
            }

            if (IsTarget(state, background, soft))
            {
                if (record != null && !automatic) record.Automatic = false;
                if (!automatic) _manualRestores.Remove(pid);
                state.Status = ApplyStatus.AlreadyBound;
                state.Message = "当前已处于目标核心配置";
                return state;
            }

            ApplyResult result = _guard.TryApplyAffinity(pid, name, target, ids, soft, background, state.InstanceKey);
            if (result.Status == ApplyStatus.Success && record == null)
            {
                _tracked[pid] = new SavedMaskRecord
                {
                    Pid = pid, ProcessName = name, InstanceKey = result.InstanceKey,
                    OriginalMask = result.PreviousMask, OriginalCpuSetIds = result.PreviousCpuSetIds,
                    Background = background, Automatic = automatic
                };
            }
            if (Succeeded(result) && record != null && !automatic) record.Automatic = false;
            if (Succeeded(result) && !automatic) _manualRestores.Remove(pid);
            return result;
        }

        public void RunMonitorCycle()
        {
            if (_isDemoMode) return;
            ProcessIndex index = ReadIndex();
            if (index == null) return;

            HashSet<string> activeGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> presetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PresetItem preset in _config.Presets)
            {
                string name = AntiCheatGuard.NormalizeProcessName(preset.ProcessName);
                presetNames.Add(name);
                if (preset.Enabled && _config.AutoMonitorEnabled && index.ByName.ContainsKey(name))
                    activeGames.Add(name);
            }
            _autoDemotionActive = _config.AutoDemoteBgOnGame && activeGames.Count > 0 && _topology.ECoreMask != 0;
            if (!_autoDemotionActive) _suspendAutoDemotion = false;

            HashSet<string> enabledRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (BackgroundRuleItem rule in _config.BackgroundRules)
                if (rule.Enabled) enabledRules.Add(AntiCheatGuard.NormalizeProcessName(rule.ProcessName));

            if (_manualRestores.Count != 0)
            {
                HashSet<int> targets = new HashSet<int>();
                foreach (string game in activeGames) targets.UnionWith(index.Find(game));
                if (_autoDemotionActive)
                {
                    foreach (string rule in enabledRules)
                        if (!presetNames.Contains(rule)) targets.UnionWith(index.Find(rule));
                }
                foreach (int pid in new List<int>(_manualRestores.Keys))
                    if (!targets.Contains(pid)) _manualRestores.Remove(pid);
            }

            int foreground = AntiCheatGuard.ForegroundPid();
            foreach (SavedMaskRecord record in new List<SavedMaskRecord>(_tracked.Values))
            {
                bool release = record.Background
                    ? (record.Pid == foreground || presetNames.Contains(record.ProcessName) ||
                       !enabledRules.Contains(record.ProcessName) || (record.Automatic && !_autoDemotionActive))
                    : (record.Automatic && !activeGames.Contains(record.ProcessName));
                if (!release) continue;
                ApplyResult result = RestoreRecord(record);
                if (!Succeeded(result)) ReportFailure(result, false);
            }

            HashSet<string> waitingKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (PresetItem preset in _config.Presets)
                RefreshPreset(index, preset, waitingKeys);
            foreach (string key in new List<string>(_firstSeenUtc.Keys))
                if (!waitingKeys.Contains(key)) _firstSeenUtc.Remove(key);

            ProcessBackgroundRules(index, _autoDemotionActive && !_suspendAutoDemotion, true);
            if (StateUpdated != null) StateUpdated();
        }

        private void RefreshPreset(ProcessIndex index, PresetItem preset, HashSet<string> waitingKeys)
        {
            string name = AntiCheatGuard.NormalizeProcessName(preset.ProcessName);
            preset.RuntimePid = 0;
            if (_guard.IsProtectedName(name))
            {
                preset.RuntimeStatusText = "黑名单保护";
                preset.RuntimeStatusKind = "shield";
                return;
            }

            bool monitor = preset.Enabled && _config.AutoMonitorEnabled;
            bool waiting = false;
            bool shielded = false;
            bool manuallyRestored = false;
            int boundPid = 0;
            foreach (int pid in index.Find(name))
            {
                if (preset.RuntimePid == 0) preset.RuntimePid = pid;
                ApplyResult state = Inspect(pid, name);
                if (state.Status != ApplyStatus.Success)
                {
                    shielded |= Shielded(state);
                    ReportFailure(state, false);
                    continue;
                }

                if (!monitor)
                {
                    if (IsTarget(state, false, _config.UseSoftCpuSets)) boundPid = pid;
                    continue;
                }
                if (_manualRestores.ContainsKey(pid))
                {
                    manuallyRestored = true;
                    continue;
                }

                waitingKeys.Add(state.InstanceKey);
                DateTime seen;
                if (!_firstSeenUtc.TryGetValue(state.InstanceKey, out seen))
                    _firstSeenUtc[state.InstanceKey] = seen = DateTime.UtcNow;
                if ((DateTime.UtcNow - seen).TotalSeconds < _config.BindDelaySeconds)
                {
                    waiting = true;
                    continue;
                }

                ApplyResult result = ApplyTracked(pid, name, state, false, true);
                if (!Succeeded(result))
                {
                    shielded |= Shielded(result);
                    ReportFailure(result, false);
                    continue;
                }

                boundPid = pid;
                if (result.Status == ApplyStatus.Success)
                {
                    AddLog(LogLevel.Success, string.Format("自动绑定大核成功：{0} (PID {1}) -> 0x{2:X}",
                        AntiCheatGuard.EnsureExeSuffix(name), pid, result.AppliedMask));
                    RaiseNotify("已自动绑定大核", AntiCheatGuard.EnsureExeSuffix(name) + " 已绑定大核");
                }
            }

            if (preset.RuntimePid == 0)
            {
                preset.RuntimeStatusText = "未运行";
                preset.RuntimeStatusKind = "idle";
            }
            else if (boundPid > 0)
            {
                preset.RuntimePid = boundPid;
                preset.RuntimeStatusText = string.Format("运行中 · 已绑大核 (PID {0})", boundPid);
                preset.RuntimeStatusKind = "pcore";
            }
            else if (shielded)
            {
                preset.RuntimeStatusText = "受保护已跳过";
                preset.RuntimeStatusKind = "shield";
            }
            else if (waiting)
            {
                preset.RuntimeStatusText = string.Format("启动缓冲中 ({0}s)", _config.BindDelaySeconds);
                preset.RuntimeStatusKind = "waiting";
            }
            else if (manuallyRestored)
            {
                preset.RuntimeStatusText = "本次运行已手动还原";
                preset.RuntimeStatusKind = "idle";
            }
            else
            {
                preset.RuntimeStatusText = string.Format(monitor ? "运行中 (PID {0})" : "运行中 · 未监控 (PID {0})", preset.RuntimePid);
                preset.RuntimeStatusKind = monitor ? "waiting" : "idle";
            }
        }

        private int ProcessBackgroundRules(ProcessIndex index, bool apply, bool automatic, bool silentIfNoChange = true)
        {
            HashSet<string> presets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PresetItem preset in _config.Presets)
                presets.Add(AntiCheatGuard.NormalizeProcessName(preset.ProcessName));

            int affected = 0;
            int skipped = 0;
            foreach (BackgroundRuleItem rule in _config.BackgroundRules)
            {
                string name = AntiCheatGuard.NormalizeProcessName(rule.ProcessName);
                if (_guard.IsProtectedName(name) || presets.Contains(name))
                {
                    rule.RuntimeStatusText = presets.Contains(name) ? "预设游戏豁免" : "系统豁免";
                    rule.RuntimeStatusKind = "shield";
                    rule.RuntimeCount = 0;
                    continue;
                }

                int total = 0;
                int eCores = 0;
                bool shielded = false;
                foreach (int pid in index.Find(name))
                {
                    total++;
                    ApplyResult state = Inspect(pid, name);
                    if (state.Status != ApplyStatus.Success)
                    {
                        shielded |= Shielded(state);
                        skipped++;
                        ReportFailure(state, false);
                        continue;
                    }

                    SavedMaskRecord saved;
                    bool soft = _tracked.TryGetValue(pid, out saved) ?
                        saved.OriginalCpuSetIds != null : _config.UseSoftCpuSets;
                    bool onECores = IsTarget(state, true, soft);
                    if (apply && rule.Enabled && (!automatic || !_manualRestores.ContainsKey(pid)))
                    {
                        int foreground = AntiCheatGuard.ForegroundPid();
                        if (foreground <= 0 || pid == foreground)
                        {
                            skipped++;
                        }
                        else
                        {
                            ApplyResult result = ApplyTracked(pid, name, state, true, automatic);
                            if (Succeeded(result))
                            {
                                onECores = true;
                                if (result.Status == ApplyStatus.Success) affected++;
                            }
                            else
                            {
                                skipped++;
                                shielded |= Shielded(result);
                                ReportFailure(result, false);
                            }
                        }
                    }
                    if (onECores) eCores++;
                }

                rule.RuntimeCount = total;
                if (total == 0)
                {
                    rule.RuntimeStatusText = "未运行";
                    rule.RuntimeStatusKind = "idle";
                }
                else if (eCores > 0)
                {
                    rule.RuntimeStatusText = eCores == total ? string.Format("已压小核 ({0})", total) :
                        string.Format("部分小核 ({0}/{1})", eCores, total);
                    rule.RuntimeStatusKind = "ecore";
                }
                else if (shielded)
                {
                    rule.RuntimeStatusText = "受保护已跳过";
                    rule.RuntimeStatusKind = "shield";
                }
                else
                {
                    rule.RuntimeStatusText = string.Format("运行中 ({0})", total);
                    rule.RuntimeStatusKind = "normal";
                }
            }

            if (apply && (affected > 0 || !silentIfNoChange))
                AddLog(affected > 0 ? LogLevel.Success : LogLevel.Info,
                    string.Format("后台压小核完成：已调整 {0} 个进程，跳过 {1} 个", affected, skipped));
            return affected;
        }

        private ApplyResult InspectSelection(int pid, string name, string expectedKey)
        {
            if (_isDemoMode)
                return new ApplyResult { Status = ApplyStatus.Failed, Message = "演示模式不操作真实进程" };
            ApplyResult state = Inspect(pid, name);
            if (state.Status == ApplyStatus.Success && expectedKey != null && state.InstanceKey != expectedKey)
                return new ApplyResult { Status = ApplyStatus.ProcessExited, Message = "原进程已退出，请刷新进程列表" };
            return state;
        }

        public ApplyResult BindProcessToPCores(int pid, string processName, string expectedKey = null)
        {
            string name = AntiCheatGuard.NormalizeProcessName(processName);
            ApplyResult state = InspectSelection(pid, name, expectedKey);
            ApplyResult result = ApplyTracked(pid, name, state, false, false);
            if (Succeeded(result))
                AddLog(LogLevel.Success, string.Format("手动绑定大核：{0} (PID {1})，{2}",
                    AntiCheatGuard.EnsureExeSuffix(name), pid, result.Message));
            else
                ReportFailure(result, true);
            if (StateUpdated != null) StateUpdated();
            return result;
        }

        public ApplyResult RestoreProcessToAllCores(int pid, string processName, string expectedKey = null)
        {
            string name = AntiCheatGuard.NormalizeProcessName(processName);
            ApplyResult state = InspectSelection(pid, name, expectedKey);
            ApplyResult result = state;
            if (state.Status == ApplyStatus.Success && _topology.AllCoreMask == 0)
                result = new ApplyResult { Status = ApplyStatus.Failed, Message = "全核掩码不可用" };
            if (result.Status == ApplyStatus.Success)
            {
                SavedMaskRecord saved;
                if (_tracked.TryGetValue(pid, out saved) && saved.OriginalCpuSetIds != null)
                    result = RestoreRecord(saved);
                if (Succeeded(result))
                    result = _guard.TryApplyAffinity(pid, name, _topology.AllCoreMask, null, false, false, state.InstanceKey);
            }

            if (Succeeded(result))
            {
                _tracked.Remove(pid);
                _manualRestores[pid] = state.InstanceKey;
                AddLog(LogLevel.Info, string.Format("已恢复全核：{0} (PID {1}) -> 0x{2:X}",
                    AntiCheatGuard.EnsureExeSuffix(name), pid, _topology.AllCoreMask));
            }
            else
                ReportFailure(result, true);
            if (StateUpdated != null) StateUpdated();
            return result;
        }

        public ApplyResult BindForegroundWindowToPCores()
        {
            IntPtr hWnd = NativeMethods.GetForegroundWindow();
            if (hWnd == IntPtr.Zero)
            {
                AddLog(LogLevel.Warning, "未检测到有效前台窗口");
                return new ApplyResult { Status = ApplyStatus.Failed, Message = "未检测到前台窗口" };
            }

            uint pidU = 0;
            NativeMethods.GetWindowThreadProcessId(hWnd, out pidU);
            int pid = (int)pidU;
            if (pid == 0 || pid == _selfPid)
            {
                AddLog(LogLevel.Warning, "当前前台窗口是 PCoreBinder 本身，请先切换到游戏窗口");
                return new ApplyResult { Status = ApplyStatus.Failed, Message = "当前前台窗口是本程序" };
            }

            string name = GetProcessBaseNameSafe(pid);
            if (string.IsNullOrEmpty(name))
            {
                AddLog(LogLevel.Warning, string.Format("无法获取前台进程 (PID {0}) 名称", pid));
                return new ApplyResult { Status = ApplyStatus.Failed, Message = "无法读取进程名" };
            }

            return BindProcessToPCores(pid, name);
        }

        public int DemoteBackgroundToECores(bool silentIfNoChange)
        {
            if (_isDemoMode) return 0;
            if (!_topology.IsHybrid || _topology.ECoreMask == 0)
            {
                AddLog(LogLevel.Warning, "当前处理器未检测到可用小核，未调整后台进程");
                return 0;
            }
            ProcessIndex index = ReadIndex();
            if (index == null) return 0;
            int affected = ProcessBackgroundRules(index, true, false, silentIfNoChange);
            if (StateUpdated != null) StateUpdated();
            return affected;
        }

        public int RestoreDemotedBackground()
        {
            return RestoreTracked(true);
        }

        public int RestoreAllTrackedProcesses()
        {
            return RestoreTracked(false);
        }

        private int RestoreTracked(bool backgroundOnly)
        {
            if (_isDemoMode) return 0;
            // 手动还原后不在下一次巡检立即压回，等本轮游戏联动结束再重新启用。
            _suspendAutoDemotion = _autoDemotionActive;
            int restored = 0;
            int failed = 0;
            foreach (SavedMaskRecord record in new List<SavedMaskRecord>(_tracked.Values))
            {
                if (backgroundOnly && !record.Background) continue;
                ApplyResult result = RestoreRecord(record);
                if (Succeeded(result))
                {
                    restored++;
                    _manualRestores[record.Pid] = record.InstanceKey;
                }
                else if (result.Status != ApplyStatus.ProcessExited)
                {
                    failed++;
                    ReportFailure(result, true);
                }
            }
            AddLog(failed == 0 ? LogLevel.Info : LogLevel.Warning,
                string.Format("按快照还原：{0} 个成功，{1} 个未恢复", restored, failed));
            if (_timer != null)
            {
                ProcessIndex index = ReadIndex();
                if (index != null) ProcessBackgroundRules(index, false, false);
            }
            if (StateUpdated != null) StateUpdated();
            return restored;
        }
        public List<RunningProcessInfo> EnumerateRunningProcesses(bool includeAllUserProcs, string searchFilter)
        {
            List<RunningProcessInfo> result = new List<RunningProcessInfo>();
            Dictionary<int, string> windowTitles = CollectVisibleWindowTitles();
            HashSet<string> presetSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _config.Presets.Count; i++)
            {
                presetSet.Add(AntiCheatGuard.NormalizeProcessName(_config.Presets[i].ProcessName));
            }

            string keyword = string.IsNullOrEmpty(searchFilter) ? string.Empty : searchFilter.Trim().ToLowerInvariant();
            Process[] procs = null;
            try
            {
                procs = Process.GetProcesses();
                for (int i = 0; i < procs.Length; i++)
                {
                    Process p = procs[i];
                    int pid = p.Id;
                    if (pid <= 4 || pid == _selfPid)
                    {
                        continue;
                    }

                    int sid = GetSessionIdSafe(p);
                    if (_currentSessionId <= 0 || sid != _currentSessionId)
                    {
                        continue;
                    }

                    string baseName = string.Empty;
                    try
                    {
                        baseName = p.ProcessName;
                    }
                    catch
                    {
                        continue;
                    }

                    string title;
                    bool hasWin = windowTitles.TryGetValue(pid, out title);
                    bool isPreset = presetSet.Contains(baseName);

                    if (!includeAllUserProcs && !hasWin && !isPreset)
                    {
                        continue;
                    }

                    string exeName = AntiCheatGuard.EnsureExeSuffix(baseName);
                    if (!string.IsNullOrEmpty(keyword))
                    {
                        bool hitName = exeName.ToLowerInvariant().Contains(keyword);
                        bool hitTitle = hasWin && title != null && title.ToLowerInvariant().Contains(keyword);
                        bool hitPid = pid.ToString().Contains(keyword);
                        if (!hitName && !hitTitle && !hitPid)
                        {
                            continue;
                        }
                    }

                    RunningProcessInfo info = new RunningProcessInfo();
                    info.Pid = pid;
                    info.BaseName = baseName;
                    info.ProcessName = exeName;
                    info.WindowTitle = hasWin ? title : string.Empty;
                    info.HasVisibleWindow = hasWin;
                    info.IsProtected = _guard.IsProtectedName(baseName);
                    info.IsPreset = isPreset;

                    if (info.IsProtected)
                    {
                        info.Kind = AffinityKind.Unknown;
                        info.StatusText = "系统/反作弊保护";
                    }
                    else
                    {
                        ApplyResult state = Inspect(pid, baseName);
                        if (state.Status == ApplyStatus.Success)
                        {
                            info.InstanceKey = state.InstanceKey;
                            info.AffinityMask = state.PreviousMask;
                            info.Kind = _topology.ClassifyAffinity(info.AffinityMask);
                            info.StatusText = _topology.GetAffinityDisplayText(info.Kind, info.AffinityMask);
                            if (IsTarget(state, true, true))
                            {
                                info.Kind = AffinityKind.ECoreOnly;
                                info.StatusText = "软引导小核";
                            }
                            else if (IsTarget(state, false, true))
                            {
                                info.Kind = AffinityKind.PCoreOnly;
                                info.StatusText = "软引导大核";
                            }
                        }
                        else
                        {
                            info.IsCircuitBroken = state.Status == ApplyStatus.AccessDeniedNow ||
                                state.Status == ApplyStatus.CircuitBroken;
                            info.IsProtected = state.Status == ApplyStatus.BlockedBlacklist;
                            info.Kind = AffinityKind.Unknown;
                            info.StatusText = info.IsCircuitBroken ? "已熔断保护" : "不可读";
                            if (state.Status == ApplyStatus.AccessDeniedNow) ReportFailure(state, false);
                        }
                    }

                    result.Add(info);
                }
            }
            catch
            {
            }
            finally
            {
                DisposeProcessArray(procs);
            }

            result.Sort(delegate(RunningProcessInfo a, RunningProcessInfo b)
            {
                if (a.IsPreset != b.IsPreset) return a.IsPreset ? -1 : 1;
                if (a.HasVisibleWindow != b.HasVisibleWindow) return a.HasVisibleWindow ? -1 : 1;
                return string.Compare(a.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase);
            });

            return result;
        }

        private Dictionary<int, string> CollectVisibleWindowTitles()
        {
            Dictionary<int, string> map = new Dictionary<int, string>();
            NativeMethods.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                try
                {
                    if (!NativeMethods.IsWindowVisible(hWnd))
                    {
                        return true;
                    }
                    int len = NativeMethods.GetWindowTextLength(hWnd);
                    if (len <= 0)
                    {
                        return true;
                    }
                    StringBuilder sb = new StringBuilder(len + 1);
                    NativeMethods.GetWindowText(hWnd, sb, sb.Capacity);
                    string text = sb.ToString().Trim();
                    if (text.Length == 0)
                    {
                        return true;
                    }
                    uint pidU;
                    NativeMethods.GetWindowThreadProcessId(hWnd, out pidU);
                    int pid = (int)pidU;
                    if (pid > 0 && !map.ContainsKey(pid))
                    {
                        map[pid] = text;
                    }
                }
                catch
                {
                }
                return true;
            }, IntPtr.Zero);
            return map;
        }

        private string GetProcessBaseNameSafe(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (_currentSessionId <= 0 || GetSessionIdSafe(p) != _currentSessionId) return string.Empty;
                    return p.ProcessName;
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        private void RaiseNotify(string title, string message)
        {
            if (!_config.SilentMode && SilentOrBalloonNotify != null)
            {
                SilentOrBalloonNotify(title, message);
            }
        }

        private static int GetSessionIdSafe(Process proc)
        {
            try
            {
                return proc.SessionId;
            }
            catch
            {
                return -1;
            }
        }

        internal static void DisposeProcessArray(Process[] procs)
        {
            if (procs == null)
            {
                return;
            }
            for (int i = 0; i < procs.Length; i++)
            {
                if (procs[i] != null)
                {
                    procs[i].Dispose();
                }
            }
        }
    }
}
