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
        public ulong AppliedMask { get; set; }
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
        private enum BackgroundOverride { None, UntilGameEnds, UntilProcessExits }

        // 覆盖和策略记录独立于还原快照。已经命中目标时无需写入，也没有快照。
        private sealed class InstanceState
        {
            internal string Key;
            internal string ProcessName;
            internal bool ManualPCoreBound;
            internal bool SkipGame;
            internal BackgroundOverride Background;
            internal bool GameApplied;
            internal bool Soft;
            internal bool PrimaryOnly;
            internal bool ConflictReported;

            internal bool AppliedFor(AppConfig config)
            {
                return GameApplied && Soft == config.UseSoftCpuSets && PrimaryOnly == config.PrimaryThreadsOnly;
            }
        }

        private readonly Dictionary<int, InstanceState> _instances = new Dictionary<int, InstanceState>();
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

        internal sealed class ProcessIndex
        {
            internal int ForegroundPid;
            internal readonly HashSet<int> Live = new HashSet<int>();
            internal Dictionary<int, long> CreationTimes;
            internal readonly HashSet<int> UnresolvedNames = new HashSet<int>();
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
            ProcessIndex index = new ProcessIndex { ForegroundPid = AntiCheatGuard.ForegroundPid() };
            try
            {
                procs = Process.GetProcesses();
                foreach (Process process in procs)
                {
                    int pid = process.Id;
                    index.Live.Add(pid);
                    if (pid <= 4 || pid == _selfPid || _currentSessionId <= 0) continue;
                    int session = GetSessionIdSafe(process);
                    if (session < 0) index.UnresolvedNames.Add(pid);
                    if (session != _currentSessionId) continue;
                    string name;
                    try { name = process.ProcessName; }
                    catch (InvalidOperationException) { index.UnresolvedNames.Add(pid); continue; }
                    if (_guard.IsProtectedName(name + ".exe")) continue;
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
            index.CreationTimes = _guard.PruneExitedPids(index.Live, _tracked.Keys);
            return index;
        }

        private bool InstanceExited(ProcessIndex index, int pid, string name, string key)
        {
            long created;
            return !index.Live.Contains(pid) ||
                (!index.UnresolvedNames.Contains(pid) && !index.Find(name).Contains(pid)) ||
                (index.CreationTimes != null && index.CreationTimes.TryGetValue(pid, out created) &&
                 created > 0 && key != _guard.BuildInstanceKey(pid, created));
        }

        private void PruneExitedInstances(ProcessIndex index)
        {
            foreach (int pid in new List<int>(_tracked.Keys))
            {
                SavedMaskRecord record = _tracked[pid];
                // 暂停时同样清理已复用的 PID。缺少时间或名称证据时保留可还原的快照。
                if (InstanceExited(index, pid, record.ProcessName, record.InstanceKey))
                {
                    _tracked.Remove(pid);
                    _instances.Remove(pid);
                    _firstSeenUtc.Remove(record.InstanceKey);
                }
            }
            foreach (int pid in new List<int>(_instances.Keys))
            {
                InstanceState instance = _instances[pid];
                // 无还原快照的 AlreadyBound 也要在已知 PID 改属其他映像时停止回读。
                if (!index.Live.Contains(pid) || (!_tracked.ContainsKey(pid) &&
                    (instance.GameApplied || instance.ManualPCoreBound) &&
                    InstanceExited(index, pid, instance.ProcessName, instance.Key)))
                    _instances.Remove(pid);
            }
        }

        private InstanceState Instance(int pid, string key)
        {
            InstanceState instance;
            if (!_instances.TryGetValue(pid, out instance) || instance.Key != key)
                _instances[pid] = instance = new InstanceState { Key = key };
            return instance;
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

        // 内部名称来自 Process.ProcessName，仅去过一次后缀。传给守卫时补回完整文件名。
        private ApplyResult Inspect(int pid, string name, bool readCpuSets = false)
        {
            SavedMaskRecord saved;
            bool tracked = _tracked.TryGetValue(pid, out saved);
            ApplyResult state = _guard.Inspect(pid, name + ".exe", readCpuSets || _config.UseSoftCpuSets ||
                (tracked && saved.OriginalCpuSetIds != null));
            if (tracked && state.Status == ApplyStatus.Success && saved.InstanceKey != state.InstanceKey)
                _tracked.Remove(pid);
            return state;
        }

        internal static AffinityKind ClassifyCpuSets(uint[] ids, uint[] p, uint[] primary, uint[] e)
        {
            if (ids == null || ids.Length == 0) return AffinityKind.Unknown;
            if (AntiCheatGuard.SameCpuSets(ids, p)) return AffinityKind.PCoreOnly;
            if (AntiCheatGuard.SameCpuSets(ids, primary)) return AffinityKind.PCorePrimary;
            if (AntiCheatGuard.SameCpuSets(ids, e)) return AffinityKind.ECoreOnly;
            return AffinityKind.Custom;
        }

        // 仅由托盘悬浮预览按需调用。与巡检共用 UI 线程，不建立全系统进程索引。
        public List<string> GetEffectivePCoreProcessLabels()
        {
            List<string> labels = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in EffectivePCoreNames())
            {
                if (!string.IsNullOrEmpty(name) && seen.Add(name))
                    labels.Add(FormatEffectiveProcessLabel(name));
            }
            return labels;
        }

        private IEnumerable<string> EffectivePCoreNames()
        {
            if (_isDemoMode)
            {
                foreach (PresetItem preset in _config.Presets)
                    if (preset.RuntimeStatusKind == "pcore")
                        yield return AntiCheatGuard.NormalizeProcessName(preset.ProcessName);
                yield break;
            }

            foreach (SavedMaskRecord saved in _tracked.Values)
            {
                if (saved.Background) continue;
                InstanceState instance;
                _instances.TryGetValue(saved.Pid, out instance);
                if (IsEffectivePCore(saved.Pid, saved.ProcessName, saved.InstanceKey, saved, instance))
                    yield return saved.ProcessName;
            }
            // AlreadyBound 无需写入，也就没有还原快照。已有快照的 PID 不重复打开。
            List<int> reused = new List<int>();
            foreach (KeyValuePair<int, InstanceState> entry in _instances)
            {
                InstanceState instance = entry.Value;
                if ((!instance.GameApplied && !instance.ManualPCoreBound) || instance.SkipGame ||
                    _tracked.ContainsKey(entry.Key)) continue;
                // 暂停或撤销规则后保留本次实例的策略，重新启用时仍尊重外部调整。
                if (!instance.ManualPCoreBound &&
                    (!_config.AutoMonitorEnabled || !IsPresetName(instance.ProcessName, true))) continue;
                if (IsEffectivePCore(entry.Key, instance.ProcessName, instance.Key, null, instance, reused))
                    yield return instance.ProcessName;
            }
            foreach (int pid in reused)
                if (!_tracked.ContainsKey(pid)) _instances.Remove(pid);
        }

        private bool IsEffectivePCore(int pid, string name, string expectedKey, SavedMaskRecord saved,
            InstanceState instance, List<int> reused = null)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(expectedKey)) return false;
            bool soft = saved != null ? saved.OriginalCpuSetIds != null :
                (instance != null ? instance.Soft : _config.UseSoftCpuSets);
            // 直接使用守卫的只读入口，避免巡检版 Inspect 在 PID 复用时修改 _tracked。
            ApplyResult state = _guard.Inspect(pid, name + ".exe", soft);
            if (state.Status == ApplyStatus.AccessDeniedNow) ReportFailure(state, false);
            if (state.Status != ApplyStatus.Success) return false;
            if (state.InstanceKey != expectedKey)
            {
                if (saved == null && reused != null) reused.Add(pid);
                return false;
            }
            if (soft)
            {
                AffinityKind sets = ClassifyCpuSets(state.PreviousCpuSetIds, _topology.PCoreCpuSetIds,
                    _topology.PCorePrimaryCpuSetIds, _topology.ECoreCpuSetIds);
                if (sets != AffinityKind.PCoreOnly && sets != AffinityKind.PCorePrimary) return false;
                ulong targetMask = _topology.GetEffectivePCoreMask(sets == AffinityKind.PCorePrimary);
                return !AntiCheatGuard.ConflictsWithHardMask(state.PreviousMask, targetMask);
            }

            AffinityKind kind = _topology.ClassifyAffinity(state.PreviousMask);
            if (kind == AffinityKind.PCoreOnly || kind == AffinityKind.PCorePrimary) return true;
            // 同构拓扑的大核掩码可能就是全核，ClassifyAffinity 会优先返回 AllCores。
            ulong applied = saved != null && saved.AppliedMask != 0 ? saved.AppliedMask :
                _topology.GetEffectivePCoreMask(instance != null ? instance.PrimaryOnly : _config.PrimaryThreadsOnly);
            return !_topology.IsHybrid && state.PreviousMask != 0 && state.PreviousMask == applied;
        }

        private string FormatEffectiveProcessLabel(string normalizedName)
        {
            // 内部名称只去过一次后缀，保留 dual.exe.exe 这样的合法文件名。
            string exeName = AntiCheatGuard.EnsureExeSuffix(normalizedName + ".exe");
            foreach (PresetItem preset in _config.Presets)
            {
                if (!string.Equals(AntiCheatGuard.NormalizeProcessName(preset.ProcessName), normalizedName,
                    StringComparison.OrdinalIgnoreCase)) continue;
                string display = (preset.DisplayName ?? string.Empty).Trim();
                if (display.Length > 0 && !string.Equals(display, exeName, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(display, normalizedName, StringComparison.OrdinalIgnoreCase))
                    return string.Format("{0} ({1})", display, exeName);
                break;
            }
            return exeName;
        }

        private bool IsTarget(ApplyResult state, bool background, bool soft)
        {
            ulong target = background ? _topology.ECoreMask : _topology.GetEffectivePCoreMask(_config.PrimaryThreadsOnly);
            if (soft)
            {
                uint[] ids = background ? _topology.ECoreCpuSetIds :
                    _topology.GetEffectivePCoreCpuSetIds(_config.PrimaryThreadsOnly);
                return ids != null && ids.Length > 0 && !AntiCheatGuard.ConflictsWithHardMask(state.PreviousMask, target)
                    && AntiCheatGuard.SameCpuSets(state.PreviousCpuSetIds, ids);
            }
            return target != 0 && state.PreviousMask == target;
        }

        private ApplyResult RestoreRecord(SavedMaskRecord record)
        {
            string exe = record.ProcessName + ".exe";
            ApplyResult result = record.OriginalCpuSetIds == null
                ? _guard.TryApplyAffinity(record.Pid, exe, record.OriginalMask, null, false, false, record.InstanceKey)
                : _guard.RestoreCpuSets(record.Pid, exe, record.OriginalMask, record.OriginalCpuSetIds, record.InstanceKey);
            // 失败的快照留给用户再次还原，错误 5 的实例由守卫拦截，不会再次打开。
            if (Succeeded(result) || result.Status == ApplyStatus.ProcessExited)
            {
                _tracked.Remove(record.Pid);
                // 从还原成功起，旧策略就已失效。后续读取或写入替代策略可能失败。
                InstanceState instance;
                if (_instances.TryGetValue(record.Pid, out instance) && instance.Key == record.InstanceKey)
                {
                    instance.GameApplied = false;
                    instance.ManualPCoreBound = false;
                }
            }
            return result;
        }

        private bool SoftTargetConflicts(int pid, ApplyResult state, ulong target)
        {
            ulong mask = state.PreviousMask;
            SavedMaskRecord saved;
            // 只预判本程序即将撤销的硬限制。外部调整过的硬掩码仍按当前值检查。
            if (_tracked.TryGetValue(pid, out saved) && saved.InstanceKey == state.InstanceKey &&
                saved.OriginalCpuSetIds == null && saved.AppliedMask == mask)
                mask = saved.OriginalMask;
            return AntiCheatGuard.ConflictsWithHardMask(mask, target);
        }

        private ApplyResult ApplyTracked(int pid, string name, ApplyResult state, bool background, bool automatic)
        {
            if (state.Status != ApplyStatus.Success) return state;
            bool manual = !automatic;
            ulong target = background ? _topology.ECoreMask : _topology.GetEffectivePCoreMask(_config.PrimaryThreadsOnly);
            uint[] ids = background ? _topology.ECoreCpuSetIds : _topology.GetEffectivePCoreCpuSetIds(_config.PrimaryThreadsOnly);
            bool soft = _config.UseSoftCpuSets;
            if (target == 0 || (soft && (ids == null || ids.Length == 0)))
                return new ApplyResult { Status = ApplyStatus.Failed, Message = "目标核心不可用，已跳过" };
            if (soft && SoftTargetConflicts(pid, state, target))
                return CpuSetConflict(pid);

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
                    if (soft && AntiCheatGuard.ConflictsWithHardMask(state.PreviousMask, target))
                        return CpuSetConflict(pid);
                    record = null;
                }
            }

            ApplyResult result;
            if (IsTarget(state, background, soft))
            {
                state.Status = ApplyStatus.AlreadyBound;
                state.Message = "当前已处于目标核心配置";
                result = state;
            }
            else
                result = _guard.TryApplyAffinity(pid, name + ".exe", target, ids, soft, background, state.InstanceKey);

            if (!Succeeded(result)) return result;
            if (result.Status == ApplyStatus.Success && record == null)
            {
                _tracked[pid] = record = new SavedMaskRecord
                {
                    Pid = pid, ProcessName = name, InstanceKey = result.InstanceKey,
                    OriginalMask = result.PreviousMask, OriginalCpuSetIds = soft ? result.PreviousCpuSetIds : null,
                    Background = background, Automatic = automatic
                };
            }
            if (record != null)
            {
                if (!soft) record.AppliedMask = target;
                if (manual) record.Automatic = false;
            }

            InstanceState instance = Instance(pid, state.InstanceKey);
            if (!background)
            {
                instance.ProcessName = name;
                if (manual || result.Status == ApplyStatus.Success) instance.ManualPCoreBound = manual;
                instance.GameApplied = automatic || IsPresetName(name);
                instance.Soft = soft;
                instance.PrimaryOnly = _config.PrimaryThreadsOnly;
                instance.SkipGame = false;
            }
            else
            {
                instance.GameApplied = false;
                instance.ManualPCoreBound = false;
            }
            if (manual) instance.Background = background ? BackgroundOverride.None : BackgroundOverride.UntilProcessExits;
            return result;
        }

        private static ApplyResult CpuSetConflict(int pid)
        {
            return new ApplyResult
            {
                Status = ApplyStatus.Failed,
                Message = string.Format("PID {0} 软引导冲突：硬亲和性与目标 CPU Sets 无交集，已跳过", pid)
            };
        }

        private bool WarnIfConflict(int pid, ApplyResult state, InstanceState instance, bool background, bool automatic)
        {
            ulong target = background ? _topology.ECoreMask : _topology.GetEffectivePCoreMask(_config.PrimaryThreadsOnly);
            bool conflict = _config.UseSoftCpuSets && target != 0 &&
                SoftTargetConflicts(pid, state, target);
            if (conflict && (!automatic || !instance.ConflictReported)) ReportFailure(CpuSetConflict(pid), true);
            instance.ConflictReported = conflict;
            return conflict;
        }

        public void RunMonitorCycle()
        {
            if (_isDemoMode) return;
            RunMonitorCycle(ReadIndex());
        }

        // 只有用户主动改变规则时，才收尾已停用项。定时巡检不为这些目标打开句柄。
        public void ReconcileRules()
        {
            if (_isDemoMode) return;
            RunMonitorCycle(ReadIndex(), true);
        }

        internal void RunMonitorCycle(ProcessIndex index, bool reconcile = false)
        {
            if (_isDemoMode || index == null) return;
            PruneExitedInstances(index);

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
            if (!_autoDemotionActive && _suspendAutoDemotion)
            {
                _suspendAutoDemotion = false;
                foreach (InstanceState instance in _instances.Values)
                    if (instance.Background == BackgroundOverride.UntilGameEnds)
                        instance.Background = BackgroundOverride.None;
            }

            HashSet<string> enabledRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (BackgroundRuleItem rule in _config.BackgroundRules)
                if (rule.Enabled) enabledRules.Add(AntiCheatGuard.NormalizeProcessName(rule.ProcessName));

            foreach (SavedMaskRecord record in new List<SavedMaskRecord>(_tracked.Values))
            {
                if (!reconcile && (!_config.AutoMonitorEnabled || !record.Background || !_config.AutoDemoteBgOnGame ||
                    !enabledRules.Contains(record.ProcessName) || presetNames.Contains(record.ProcessName))) continue;
                bool release = record.Background
                    ? (record.Pid == index.ForegroundPid || presetNames.Contains(record.ProcessName) ||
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
            if (_guard.IsProtectedName(preset.ProcessName))
            {
                preset.RuntimeStatusText = "黑名单保护";
                preset.RuntimeStatusKind = "shield";
                return;
            }

            bool monitor = preset.Enabled && _config.AutoMonitorEnabled;
            bool waiting = false;
            bool shielded = false;
            bool manuallyRestored = false;
            bool adjusted = false;
            bool conflict = false;
            int boundPid = 0;
            foreach (int pid in index.Find(name))
            {
                if (preset.RuntimePid == 0) preset.RuntimePid = pid;
                if (!monitor) continue;
                ApplyResult state = Inspect(pid, name);
                if (state.Status != ApplyStatus.Success)
                {
                    shielded |= Shielded(state);
                    ReportFailure(state, false);
                    continue;
                }

                InstanceState instance = Instance(pid, state.InstanceKey);
                if (instance.SkipGame)
                {
                    manuallyRestored = true;
                    continue;
                }
                // 已按当前策略处理过的实例只读状态，尊重游戏或用户随后作出的调整。
                if (instance.AppliedFor(_config))
                {
                    if (WarnIfConflict(pid, state, instance, false, true)) conflict = true;
                    else if (IsTarget(state, false, _config.UseSoftCpuSets)) boundPid = pid;
                    else adjusted = true;
                    continue;
                }

                waitingKeys.Add(state.InstanceKey);
                DateTime seen;
                if (!_firstSeenUtc.TryGetValue(state.InstanceKey, out seen))
                    _firstSeenUtc[state.InstanceKey] = seen = DateTime.UtcNow;
                if (!instance.GameApplied && (DateTime.UtcNow - seen).TotalSeconds < _config.BindDelaySeconds)
                {
                    waiting = true;
                    continue;
                }
                if (WarnIfConflict(pid, state, instance, false, true))
                {
                    conflict = true;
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
                        name + ".exe", pid, result.AppliedMask));
                    RaiseNotify("已自动绑定大核", name + ".exe 已绑定大核");
                }
            }

            if (preset.RuntimePid == 0)
            {
                preset.RuntimeStatusText = "未运行";
                preset.RuntimeStatusKind = "idle";
            }
            else if (conflict)
            {
                preset.RuntimeStatusText = "CPU Sets 与硬掩码冲突";
                preset.RuntimeStatusKind = "error";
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
            else if (adjusted)
            {
                preset.RuntimeStatusText = "本次已绑 · 后续已调整";
                preset.RuntimeStatusKind = "idle";
            }
            else
            {
                preset.RuntimeStatusText = string.Format(monitor ? "运行中 (PID {0})" : "运行中 · 未监控 (PID {0})", preset.RuntimePid);
                preset.RuntimeStatusKind = monitor ? "waiting" : "idle";
            }
        }

        internal int ProcessBackgroundRules(ProcessIndex index, bool apply, bool automatic, bool silentIfNoChange = true)
        {
            HashSet<string> presets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PresetItem preset in _config.Presets)
                presets.Add(AntiCheatGuard.NormalizeProcessName(preset.ProcessName));

            int affected = 0;
            int skipped = 0;
            foreach (BackgroundRuleItem rule in _config.BackgroundRules)
            {
                string name = AntiCheatGuard.NormalizeProcessName(rule.ProcessName);
                if (_guard.IsProtectedName(rule.ProcessName) || presets.Contains(name))
                {
                    rule.RuntimeStatusText = presets.Contains(name) ? "预设游戏豁免" : "系统豁免";
                    rule.RuntimeStatusKind = "shield";
                    rule.RuntimeCount = 0;
                    continue;
                }

                int total = 0;
                int eCores = 0;
                bool shielded = false;
                bool conflict = false;
                foreach (int pid in index.Find(name))
                {
                    total++;
                    if (!apply || !rule.Enabled) continue;
                    if (index.ForegroundPid <= 0 || pid == index.ForegroundPid)
                    {
                        skipped++;
                        continue;
                    }
                    ApplyResult state = Inspect(pid, name);
                    if (state.Status != ApplyStatus.Success)
                    {
                        shielded |= Shielded(state);
                        skipped++;
                        ReportFailure(state, false);
                        continue;
                    }

                    InstanceState instance = Instance(pid, state.InstanceKey);
                    if (automatic && instance.Background != BackgroundOverride.None) continue;
                    if (WarnIfConflict(pid, state, instance, true, automatic))
                    {
                        conflict = true;
                        skipped++;
                        continue;
                    }

                    ApplyResult result = ApplyTracked(pid, name, state, true, automatic);
                    if (Succeeded(result))
                    {
                        eCores++;
                        if (result.Status == ApplyStatus.Success) affected++;
                    }
                    else
                    {
                        skipped++;
                        SavedMaskRecord saved;
                        if (_tracked.TryGetValue(pid, out saved) && saved.Background && !saved.Automatic &&
                            IsTarget(state, true, saved.OriginalCpuSetIds != null))
                            eCores++;
                        else
                            shielded |= Shielded(result);
                        ReportFailure(result, false);
                    }
                }

                rule.RuntimeCount = total;
                if (total == 0)
                {
                    rule.RuntimeStatusText = "未运行";
                    rule.RuntimeStatusKind = "idle";
                }
                else if (conflict)
                {
                    rule.RuntimeStatusText = "CPU Sets 与硬掩码冲突";
                    rule.RuntimeStatusKind = "error";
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
                    name + ".exe", pid, result.Message));
            else
                ReportFailure(result, true);
            if (StateUpdated != null) StateUpdated();
            return result;
        }

        private bool IsPresetName(string name, bool enabledOnly = false)
        {
            return _config.Presets.Exists(delegate(PresetItem preset)
            {
                return (!enabledOnly || preset.Enabled) && string.Equals(AntiCheatGuard.NormalizeProcessName(preset.ProcessName), name,
                    StringComparison.OrdinalIgnoreCase);
            });
        }

        private void MarkManualRestore(int pid, string key, string name, bool background)
        {
            InstanceState instance = Instance(pid, key);
            instance.GameApplied = false;
            instance.ManualPCoreBound = false;
            if (background)
                instance.Background = _autoDemotionActive ? BackgroundOverride.UntilGameEnds : BackgroundOverride.None;
            else if (IsPresetName(name))
                instance.SkipGame = true;
            else
                instance.Background = BackgroundOverride.UntilProcessExits;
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
                if (Succeeded(result) && state.PreviousMask != _topology.AllCoreMask)
                    result = _guard.TryApplyAffinity(pid, name + ".exe", _topology.AllCoreMask, null, false, false, state.InstanceKey);
                else if (result == state)
                {
                    result.Status = ApplyStatus.AlreadyBound;
                    result.Message = "当前已处于全核配置";
                }
            }

            if (Succeeded(result))
            {
                _tracked.Remove(pid);
                MarkManualRestore(pid, state.InstanceKey, name, false);
                AddLog(LogLevel.Info, string.Format("已恢复全核：{0} (PID {1}) -> 0x{2:X}",
                    name + ".exe", pid, _topology.AllCoreMask));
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

            return BindProcessToPCores(pid, name + ".exe");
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
            PruneExitedInstances(index);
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
                    MarkManualRestore(record.Pid, record.InstanceKey, record.ProcessName, record.Background);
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

                    string exeName = baseName + ".exe";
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
                    info.IsProtected = _guard.IsProtectedName(exeName);
                    info.IsPreset = isPreset;

                    if (info.IsProtected)
                    {
                        info.Kind = AffinityKind.Unknown;
                        info.StatusText = "系统/反作弊保护";
                    }
                    else
                    {
                        ApplyResult state = Inspect(pid, baseName, true);
                        if (state.Status == ApplyStatus.Success)
                        {
                            info.InstanceKey = state.InstanceKey;
                            info.AffinityMask = state.PreviousMask;
                            info.Kind = _topology.ClassifyAffinity(info.AffinityMask);
                            info.StatusText = _topology.GetAffinityDisplayText(info.Kind, info.AffinityMask);
                            DescribeCpuSets(info, state.PreviousCpuSetIds);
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

        internal void DescribeCpuSets(RunningProcessInfo info, uint[] ids)
        {
            AffinityKind kind = ClassifyCpuSets(ids, _topology.PCoreCpuSetIds,
                _topology.PCorePrimaryCpuSetIds, _topology.ECoreCpuSetIds);
            if (kind == AffinityKind.Unknown) return;

            ulong mask = 0;
            int mapped = 0;
            foreach (CoreInfo core in _topology.Cores)
            {
                if (Array.IndexOf(ids, core.CpuSetId) < 0) continue;
                mask |= 1UL << core.LogicalIndex;
                mapped++;
            }
            if (mask == 0 || mapped != ids.Length)
                kind = AffinityKind.Custom;
            else if (info.AffinityMask != 0 && AntiCheatGuard.ConflictsWithHardMask(info.AffinityMask, mask))
            {
                info.Kind = AffinityKind.Custom;
                info.StatusText = "CPU Sets 冲突";
                return;
            }

            info.Kind = kind;
            switch (kind)
            {
                case AffinityKind.ECoreOnly: info.StatusText = "软引导小核"; break;
                case AffinityKind.PCoreOnly: info.StatusText = "软引导大核"; break;
                case AffinityKind.PCorePrimary: info.StatusText = "软引导物理大核"; break;
                default: info.StatusText = "自定义 CPU Sets"; break;
            }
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
