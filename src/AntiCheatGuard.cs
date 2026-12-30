using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PCoreBinder
{
    public enum ApplyStatus
    {
        Success = 0,
        AlreadyBound = 1,
        BlockedBlacklist = 2,
        CircuitBroken = 3,
        AccessDeniedNow = 4,
        ProcessExited = 5,
        Failed = 6
    }

    public class ApplyResult
    {
        public ApplyStatus Status { get; set; }
        public string Message { get; set; }
        public ulong PreviousMask { get; set; }
        public ulong SystemMask { get; set; }
        public uint[] PreviousCpuSetIds { get; set; }
        public ulong AppliedMask { get; set; }
        public int Win32Error { get; set; }
        public string InstanceKey { get; set; }
    }

    public class AntiCheatGuard
    {
        // 桌面会话豁免清单：仅包含桌面 shell/音频链路、反作弊组件与本程序自身（Session 0 系统服务已由 SessionId 自动过滤）
        private static readonly HashSet<string> ProtectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "dwm", "audiodg", "taskmgr", "sihost", "taskhostw", "ctfmon",
            "runtimebroker", "searchhost", "shellexperiencehost", "startmenuexperiencehost",
            "winlogon", "csrss", "fontdrvhost", "textinputhost", "applicationframehost",
            "pcorebinder",
            "vgc", "vgtray",
            "easyanticheat", "easyanticheat_eos",
            "beservice", "battleye",
            "sguard64", "sguardsvc64", "ace-tray"
        };

        private readonly object _lockObj = new object();
        private readonly int _selfPid;
        private readonly int _session;
        // 先按 PID 拦截，避免为查询创建时间再次打开被拒绝的进程。值保存熔断的实例键。
        private readonly Dictionary<int, string> _circuitBroken = new Dictionary<int, string>();

        public AntiCheatGuard()
        {
            using (Process self = Process.GetCurrentProcess())
            {
                _selfPid = self.Id;
                _session = self.SessionId;
            }
        }

        public int CircuitBrokenCount
        {
            get
            {
                lock (_lockObj)
                {
                    return _circuitBroken.Count;
                }
            }
        }

        public static string NormalizeProcessName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }
            string s = name.Trim();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 4);
            }
            return s;
        }

        public static string EnsureExeSuffix(string name)
        {
            string norm = NormalizeProcessName(name);
            if (string.IsNullOrEmpty(norm))
            {
                return string.Empty;
            }
            return norm + ".exe";
        }

        public bool IsProtectedName(string processName)
        {
            string norm = NormalizeProcessName(processName);
            if (string.IsNullOrEmpty(norm))
            {
                return true;
            }
            return ProtectedNames.Contains(norm);
        }

        public string BuildInstanceKey(int pid, long creationTime)
        {
            return pid.ToString() + "_" + creationTime.ToString();
        }

        // 熔断和还原记录共用一次系统快照，不为核对创建时间打开目标句柄。
        internal Dictionary<int, long> PruneExitedPids(HashSet<int> livePids, IEnumerable<int> trackedPids = null)
        {
            if (livePids == null || !livePids.Contains(_selfPid)) return null;
            lock (_lockObj)
            {
                HashSet<int> wanted = new HashSet<int>();
                if (trackedPids != null) wanted.UnionWith(trackedPids);
                foreach (int pid in new List<int>(_circuitBroken.Keys))
                {
                    if (!livePids.Contains(pid)) _circuitBroken.Remove(pid);
                    else if (_circuitBroken[pid] != BuildInstanceKey(pid, 0)) wanted.Add(pid);
                }
                if (wanted.Count == 0) return null;
                Dictionary<int, long> observed = ReadCreationTimes(wanted);
                if (observed == null) return null;
                foreach (KeyValuePair<int, long> entry in observed)
                {
                    // 即使托管记录提供了这个 PID，未知时间的熔断也只能在 PID 消失时释放。
                    string denied;
                    if (_circuitBroken.TryGetValue(entry.Key, out denied) &&
                        denied != BuildInstanceKey(entry.Key, 0) && denied != BuildInstanceKey(entry.Key, entry.Value))
                        _circuitBroken.Remove(entry.Key);
                }
                return observed;
            }
        }

        private Dictionary<int, long> ReadCreationTimes(HashSet<int> wanted)
        {
            // x64 SYSTEM_PROCESS_INFORMATION 前缀，布局同 .NET Framework 的 ProcessManager。
            // CreateTime 属于保留区。每次与本进程的 FILETIME 核对，布局或数据不符则保持熔断。
            const int creationOffset = 32, pidOffset = 80, prefixSize = 88;
            const int systemProcessInformation = 5, lengthMismatch = unchecked((int)0xC0000004);
            if (IntPtr.Size != 8) return null;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                NativeMethods.FILETIME self, exit, kernel, user;
                if (!NativeMethods.GetProcessTimes(new IntPtr(-1), out self, out exit, out kernel, out user) ||
                    self.ToInt64() <= 0) return null;
                int length;
                NativeMethods.NtQuerySystemInformation(systemProcessInformation, IntPtr.Zero, 0, out length);
                for (int attempt = 0; attempt < 3 && length > 0 && length <= 64 * 1024 * 1024; attempt++)
                {
                    int capacity = length + 65536;
                    buffer = Marshal.AllocHGlobal(capacity);
                    int status = NativeMethods.NtQuerySystemInformation(systemProcessInformation, buffer, capacity, out length);
                    if (status == lengthMismatch)
                    {
                        Marshal.FreeHGlobal(buffer);
                        buffer = IntPtr.Zero;
                        continue;
                    }
                    if (status != 0 || length > capacity) return null;
                    bool verified = false;
                    Dictionary<int, long> times = new Dictionary<int, long>();
                    for (int offset = 0; offset <= length - prefixSize; )
                    {
                        int next = Marshal.ReadInt32(buffer, offset);
                        long pid = Marshal.ReadInt64(buffer, offset + pidOffset);
                        long created = Marshal.ReadInt64(buffer, offset + creationOffset);
                        if (pid == _selfPid) verified = created == self.ToInt64();
                        if (pid > 0 && pid <= int.MaxValue && wanted.Contains((int)pid) && created > 0)
                            times.Add((int)pid, created);
                        if (next == 0) return verified ? times : null;
                        if (next < prefixSize || next > length - offset || next % 8 != 0) return null;
                        offset += next;
                    }
                    return null;
                }
            }
            catch (EntryPointNotFoundException) { }
            catch (DllNotFoundException) { }
            catch (ArgumentException) { }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            }
            return null;
        }

        internal virtual ApplyResult Inspect(int pid, string name, bool readCpuSets)
        {
            return Access(pid, name, null, null, null, readCpuSets, false, false);
        }

        internal ApplyResult InspectSelfForTest(bool readCpuSets)
        {
            return Access(_selfPid, "selftest", null, null, null, readCpuSets, false, true);
        }

        internal ApplyResult TryApplyToSelfForTest(ulong targetMask, uint[] cpuSetIds, bool soft)
        {
            return Access(_selfPid, "selftest", null, targetMask, cpuSetIds, soft, false, true);
        }

        public virtual ApplyResult TryApplyAffinity(int pid, string processName, ulong targetMask,
            uint[] cpuSetIds, bool useSoftCpuSets, bool skipForeground, string expectedKey = null)
        {
            return Access(pid, processName, expectedKey, targetMask, cpuSetIds, useSoftCpuSets, skipForeground, false);
        }

        internal virtual ApplyResult RestoreCpuSets(int pid, string processName, ulong originalMask,
            uint[] ids, string expectedKey)
        {
            // 原样还原时 originalMask 为快照时的硬掩码，不能用它推断原 CPU Set 的范围。
            return Access(pid, processName, expectedKey, originalMask, ids, true, false, false, true);
        }

        internal static bool ConflictsWithHardMask(ulong hardMask, ulong targetMask)
        {
            return (hardMask & targetMask) == 0;
        }

        internal static bool SameCpuSets(uint[] a, uint[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            return new HashSet<uint>(a).SetEquals(b);
        }

        internal static int ForegroundPid()
        {
            IntPtr window = NativeMethods.GetForegroundWindow();
            uint pid;
            if (window == IntPtr.Zero || NativeMethods.GetWindowThreadProcessId(window, out pid) == 0)
                return 0;
            return (int)pid;
        }

        private static ApplyResult Stop(ApplyResult result, ApplyStatus status, string message)
        {
            result.Status = status;
            result.Message = message;
            return result;
        }

        internal ApplyResult Win32Failure(ApplyResult result, int pid, string operation, int error, bool opening,
            bool checkingSession = false)
        {
            result.Win32Error = error;
            if (error == NativeMethods.ERROR_ACCESS_DENIED)
            {
                // 初次打开或读取时间即遭拒绝时，无法获取创建时间。保守锁定该 PID，绝不使用 0 时间写入。
                if (opening || string.IsNullOrEmpty(result.InstanceKey)) result.InstanceKey = BuildInstanceKey(pid, 0);
                lock (_lockObj) _circuitBroken[pid] = result.InstanceKey;
                return Stop(result, ApplyStatus.AccessDeniedNow,
                    string.Format("PID {0} {1}被拒绝（错误码 5），已熔断，不再重试", pid, operation));
            }

            if ((opening || checkingSession) && error == NativeMethods.ERROR_INVALID_PARAMETER)
                return Stop(result, ApplyStatus.ProcessExited, string.Format("PID {0} 已退出", pid));
            return Stop(result, ApplyStatus.Failed, string.Format("PID {0} {1}失败，Win32 错误码 {2}", pid, operation, error));
        }

        private ApplyResult ReadState(IntPtr handle, int pid, string name, string expectedKey,
            bool soft, bool selfTest, ApplyResult result)
        {
            NativeMethods.FILETIME creation, exit, kernel, user;
            if (!NativeMethods.GetProcessTimes(handle, out creation, out exit, out kernel, out user))
                return Win32Failure(result, pid, "读取创建时间", Marshal.GetLastWin32Error(), false);

            if (creation.ToInt64() <= 0)
                return Stop(result, ApplyStatus.Failed, "无法确认进程创建时间，已跳过");
            result.InstanceKey = BuildInstanceKey(pid, creation.ToInt64());
            if (expectedKey != null && !string.Equals(result.InstanceKey, expectedKey, StringComparison.Ordinal))
                return Stop(result, ApplyStatus.ProcessExited, "原进程已退出，PID 已复用，已跳过");

            if (!selfTest)
            {
                uint session;
                if (!NativeMethods.ProcessIdToSessionId(pid, out session))
                    return Win32Failure(result, pid, "校验会话", Marshal.GetLastWin32Error(), false, checkingSession: true);
                if (session == 0 || session != _session)
                    return Stop(result, ApplyStatus.BlockedBlacklist, "系统或其他用户会话，已跳过");

                StringBuilder path = new StringBuilder(1024);
                uint capacity = (uint)path.Capacity;
                if (!NativeMethods.QueryFullProcessImageName(handle, 0, path, ref capacity))
                    return Win32Failure(result, pid, "核对映像名", Marshal.GetLastWin32Error(), false);
                string actual = Path.GetFileName(path.ToString());
                if (IsProtectedName(actual))
                    return Stop(result, ApplyStatus.BlockedBlacklist, "系统或反作弊组件，已跳过");
                if (!string.Equals(actual, EnsureExeSuffix(name), StringComparison.OrdinalIgnoreCase))
                    return Stop(result, ApplyStatus.ProcessExited, "进程映像名已变化，已跳过");
            }

            UIntPtr process, system;
            if (!NativeMethods.GetProcessAffinityMask(handle, out process, out system))
                return Win32Failure(result, pid, "读取亲和性", Marshal.GetLastWin32Error(), false);

            result.PreviousMask = process.ToUInt64();
            result.SystemMask = system.ToUInt64();
            if (result.PreviousMask == 0 || result.SystemMask == 0)
                return Stop(result, ApplyStatus.Failed, "无法取得有效亲和性快照，已跳过");

            if (soft)
            {
                // 本程序只支持单个处理器组，读取失败时不能用硬掩码代替原 CPU Sets。
                uint[] ids = new uint[64];
                uint count;
                if (!NativeMethods.GetProcessDefaultCpuSets(handle, ids, (uint)ids.Length, out count))
                    return Win32Failure(result, pid, "读取 CPU Sets", Marshal.GetLastWin32Error(), false);
                if (count > ids.Length)
                    return Stop(result, ApplyStatus.Failed, "CPU Sets 超出单处理器组范围");
                Array.Resize(ref ids, (int)count);
                result.PreviousCpuSetIds = ids;
            }
            return Stop(result, ApplyStatus.Success, "读取成功");
        }

        // 读、写、还原和熔断共享同一临界区。写入前用同一写句柄重新核验身份并保存真实原值。
        private ApplyResult Access(int pid, string name, string expectedKey, ulong? target,
            uint[] ids, bool soft, bool skipForeground, bool selfTest, bool restoringCpuSets = false)
        {
            // expectedKey 仅用于比较。只有当前句柄的 GetProcessTimes 成功后才能确认实例。
            ApplyResult result = new ApplyResult { AppliedMask = target.GetValueOrDefault() };
            if (!selfTest && (pid <= 4 || pid == _selfPid || _session <= 0 || IsProtectedName(name)))
                return Stop(result, ApplyStatus.BlockedBlacklist,
                    string.Format("已拦截受保护进程 {0}（系统/反作弊黑名单）", EnsureExeSuffix(name)));
            if (target.HasValue && (target.Value == 0 || (soft && ids == null)))
                return Stop(result, ApplyStatus.Failed, "目标核心配置无效，未修改进程");

            lock (_lockObj)
            {
                string denied;
                if (_circuitBroken.TryGetValue(pid, out denied))
                {
                    result.InstanceKey = denied;
                    result.Win32Error = NativeMethods.ERROR_ACCESS_DENIED;
                    return Stop(result, ApplyStatus.CircuitBroken,
                        string.Format("PID {0} 已熔断保护，不再重试", pid));
                }

                IntPtr handle = IntPtr.Zero;
                try
                {
                    if (!selfTest)
                    {
                        uint session;
                        if (!NativeMethods.ProcessIdToSessionId(pid, out session))
                            return Win32Failure(result, pid, "查询会话", Marshal.GetLastWin32Error(), true);
                        if (session == 0 || session != _session)
                            return Stop(result, ApplyStatus.BlockedBlacklist, "系统或其他用户会话，已跳过");
                    }

                    if (target.HasValue && !selfTest && string.IsNullOrEmpty(expectedKey))
                    {
                        ApplyResult observed = Inspect(pid, name, soft);
                        if (observed.Status != ApplyStatus.Success) return observed;
                        expectedKey = observed.InstanceKey;
                    }

                    uint rights = target.HasValue ? NativeMethods.PROCESS_SET_AND_QUERY_LIMITED
                                                  : NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION;
                    handle = NativeMethods.OpenProcess(rights, false, pid);
                    if (handle == IntPtr.Zero)
                        return Win32Failure(result, pid, "打开进程", Marshal.GetLastWin32Error(), true);

                    result = ReadState(handle, pid, name, expectedKey, soft, selfTest, result);
                    if (!target.HasValue || result.Status != ApplyStatus.Success) return result;
                    if ((target.Value & result.SystemMask) != target.Value)
                        return Stop(result, ApplyStatus.Failed, "目标核心超出系统可用范围，未修改进程");
                    if (soft && !restoringCpuSets && ids.Length > 0 &&
                        ConflictsWithHardMask(result.PreviousMask, target.Value))
                        return Stop(result, ApplyStatus.Failed, "CPU Sets 与硬亲和性掩码冲突，无交集，未修改进程");
                    if (soft ? SameCpuSets(result.PreviousCpuSetIds, ids) : result.PreviousMask == target.Value)
                        return Stop(result, ApplyStatus.AlreadyBound, "当前已处于目标核心配置");

                    if (skipForeground)
                    {
                        int foreground = ForegroundPid();
                        if (foreground <= 0 || foreground == pid)
                            return Stop(result, ApplyStatus.BlockedBlacklist, "前台窗口受保护或无法确认，已跳过");
                    }

                    bool ok = soft
                        ? NativeMethods.SetProcessDefaultCpuSets(handle, ids.Length == 0 ? null : ids, (uint)ids.Length)
                        : NativeMethods.SetProcessAffinityMask(handle, new UIntPtr(target.Value));
                    if (!ok)
                        return Win32Failure(result, pid, "设置核心", Marshal.GetLastWin32Error(), false);

                    return Stop(result, ApplyStatus.Success,
                        string.Format("PID {0} 已设为{1} 0x{2:X}", pid, soft ? "软引导" : "硬绑定", target.Value));
                }
                catch (Exception ex)
                {
                    return Stop(result, ApplyStatus.Failed, string.Format("操作 PID {0} 异常：{1}", pid, ex.Message));
                }
                finally
                {
                    if (handle != IntPtr.Zero) NativeMethods.CloseHandle(handle);
                }
            }
        }
    }
}
