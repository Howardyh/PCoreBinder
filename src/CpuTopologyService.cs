using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PCoreBinder
{
    public class CoreInfo
    {
        public int LogicalIndex { get; set; }
        public int CoreIndex { get; set; }
        public int EfficiencyClass { get; set; }
        public uint CpuSetId { get; set; }
        public bool IsPCore { get; set; }
        public bool IsPrimaryThread { get; set; }
    }

    public enum AffinityKind
    {
        Unknown = 0,
        AllCores = 1,
        PCoreOnly = 2,
        PCorePrimary = 3,
        ECoreOnly = 4,
        Custom = 5
    }

    public class CpuTopologyService
    {
        public string CpuName { get; private set; }
        public bool IsHybrid { get; private set; }
        public int TotalLogicalCores { get; private set; }
        public int PCoreLogicalCount { get; private set; }
        public int PCorePhysicalCount { get; private set; }
        public int ECoreLogicalCount { get; private set; }
        public bool HyperThreadingEnabled { get; private set; }

        public ulong PCoreMask { get; private set; }
        public ulong PCorePrimaryMask { get; private set; }
        public ulong ECoreMask { get; private set; }
        public ulong AllCoreMask { get; private set; }

        public uint[] PCoreCpuSetIds { get; private set; }
        public uint[] PCorePrimaryCpuSetIds { get; private set; }
        public uint[] ECoreCpuSetIds { get; private set; }

        public List<CoreInfo> Cores { get; private set; }
        public string PCoreRangeText { get; private set; }
        public string ECoreRangeText { get; private set; }
        public string SummaryText { get; private set; }

        public CpuTopologyService()
        {
            Cores = new List<CoreInfo>();
            CpuName = ReadCpuNameFromRegistry();
            DetectTopology();
        }

        // 用确定的混合拓扑验证主线程策略，不依赖本机 BIOS 是否开启超线程。
        internal CpuTopologyService(List<CoreInfo> cores)
        {
            Cores = cores;
            ClassifyCores();
        }

        private string ReadCpuNameFromRegistry()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("ProcessorNameString");
                        if (val != null)
                        {
                            return val.ToString().Trim();
                        }
                    }
                }
            }
            catch
            {
            }
            return "Intel / AMD Processor";
        }

        private void DetectTopology()
        {
            Cores.Clear();
            bool multipleGroups = false;
            bool loaded = false;

            try
            {
                uint capacity;
                NativeMethods.GetSystemCpuSetInformation(IntPtr.Zero, 0, out capacity, IntPtr.Zero, 0);
                if (capacity > 0 && capacity <= int.MaxValue)
                {
                    IntPtr buf = Marshal.AllocHGlobal((int)capacity);
                    try
                    {
                        uint length;
                        if (NativeMethods.GetSystemCpuSetInformation(buf, capacity, out length, IntPtr.Zero, 0)
                            && length <= capacity)
                        {
                            loaded = ReadCpuSets(buf, (int)length, out multipleGroups);
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buf);
                    }
                }
            }
            catch
            {
                loaded = false;
            }

            if (!loaded)
            {
                // 不编造 CPU Set ID，不把组内的位编号当作全系统掩码。
                Cores.Clear();
                PCoreCpuSetIds = PCorePrimaryCpuSetIds = ECoreCpuSetIds = new uint[0];
                PCoreRangeText = ECoreRangeText = "未知";
                SummaryText = multipleGroups ? "多个处理器组，已暂停绑定" : "无法确认 CPU 拓扑，已暂停绑定";
                return;
            }

            ClassifyCores();
        }

        private bool ReadCpuSets(IntPtr buffer, int length, out bool multipleGroups)
        {
            multipleGroups = false;
            int recordSize = Marshal.SizeOf(typeof(NativeMethods.SYSTEM_CPU_SET_INFORMATION));
            HashSet<int> indices = new HashSet<int>();
            HashSet<uint> ids = new HashSet<uint>();
            for (int offset = 0; offset < length; )
            {
                // 先验证变长记录的 Size 和 Type，再读取已知类型的完整结构。
                if (length - offset < 8) return false;
                IntPtr record = IntPtr.Add(buffer, offset);
                int size = Marshal.ReadInt32(record);
                if (size < 8 || size > length - offset) return false;
                offset += size;
                if (Marshal.ReadInt32(record, 4) != 0) continue;
                if (size < recordSize) return false;
                NativeMethods.SYSTEM_CPU_SET_INFORMATION info =
                    (NativeMethods.SYSTEM_CPU_SET_INFORMATION)Marshal.PtrToStructure(
                        record, typeof(NativeMethods.SYSTEM_CPU_SET_INFORMATION));
                if (info.Group != 0)
                {
                    multipleGroups = true;
                    return false;
                }
                if (info.LogicalProcessorIndex >= 64 || !indices.Add(info.LogicalProcessorIndex)
                    || !ids.Add(info.Id)) return false;
                Cores.Add(new CoreInfo
                {
                    LogicalIndex = info.LogicalProcessorIndex, CoreIndex = info.CoreIndex,
                    EfficiencyClass = info.EfficiencyClass, CpuSetId = info.Id
                });
            }
            return Cores.Count != 0;
        }

        private void ClassifyCores()
        {
            Cores.Sort(delegate(CoreInfo a, CoreInfo b)
            {
                return a.LogicalIndex.CompareTo(b.LogicalIndex);
            });

            int minEff = int.MaxValue;
            int maxEff = int.MinValue;
            for (int i = 0; i < Cores.Count; i++)
            {
                if (Cores[i].EfficiencyClass < minEff) minEff = Cores[i].EfficiencyClass;
                if (Cores[i].EfficiencyClass > maxEff) maxEff = Cores[i].EfficiencyClass;
            }

            IsHybrid = maxEff > minEff;

            ulong pMask = 0;
            ulong pPrimaryMask = 0;
            ulong eMask = 0;
            ulong allMask = 0;

            List<uint> pIds = new List<uint>();
            List<uint> pPrimaryIds = new List<uint>();
            List<uint> eIds = new List<uint>();

            HashSet<int> seenPCoreIndices = new HashSet<int>();
            List<int> pLogicals = new List<int>();
            List<int> eLogicals = new List<int>();

            for (int i = 0; i < Cores.Count; i++)
            {
                CoreInfo ci = Cores[i];
                ulong bit = 1UL << ci.LogicalIndex;
                allMask |= bit;

                // 同时存在低功耗小核、普通小核和大核时，仅最高性能级归为大核。
                bool isP = ci.EfficiencyClass == maxEff;
                ci.IsPCore = isP;

                if (isP)
                {
                    pMask |= bit;
                    pIds.Add(ci.CpuSetId);
                    pLogicals.Add(ci.LogicalIndex);

                    if (!seenPCoreIndices.Contains(ci.CoreIndex))
                    {
                        seenPCoreIndices.Add(ci.CoreIndex);
                        ci.IsPrimaryThread = true;
                        pPrimaryMask |= bit;
                        pPrimaryIds.Add(ci.CpuSetId);
                    }
                    else
                    {
                        ci.IsPrimaryThread = false;
                    }
                }
                else
                {
                    ci.IsPrimaryThread = true;
                    eMask |= bit;
                    eIds.Add(ci.CpuSetId);
                    eLogicals.Add(ci.LogicalIndex);
                }
            }

            TotalLogicalCores = Cores.Count;
            PCoreLogicalCount = pLogicals.Count;
            PCorePhysicalCount = seenPCoreIndices.Count;
            ECoreLogicalCount = eLogicals.Count;
            HyperThreadingEnabled = PCoreLogicalCount > PCorePhysicalCount;

            PCoreMask = pMask;
            PCorePrimaryMask = pPrimaryMask;
            ECoreMask = eMask;
            AllCoreMask = allMask;

            PCoreCpuSetIds = pIds.ToArray();
            PCorePrimaryCpuSetIds = pPrimaryIds.ToArray();
            ECoreCpuSetIds = eIds.ToArray();

            PCoreRangeText = FormatIndexRanges(pLogicals);
            ECoreRangeText = ECoreLogicalCount > 0 ? FormatIndexRanges(eLogicals) : "无";

            if (IsHybrid)
            {
                SummaryText = string.Format("{0} 大核 (CPU {1}) · {2} 小核 (CPU {3})",
                    PCoreLogicalCount, PCoreRangeText, ECoreLogicalCount, ECoreRangeText);
            }
            else
            {
                SummaryText = string.Format("同构处理器 · 共 {0} 线程 (CPU {1})",
                    TotalLogicalCores, PCoreRangeText);
            }
        }

        public ulong GetEffectivePCoreMask(bool primaryThreadsOnly)
        {
            if (primaryThreadsOnly && PCorePrimaryMask != 0)
            {
                return PCorePrimaryMask;
            }
            return PCoreMask;
        }

        public uint[] GetEffectivePCoreCpuSetIds(bool primaryThreadsOnly)
        {
            if (primaryThreadsOnly && PCorePrimaryCpuSetIds != null && PCorePrimaryCpuSetIds.Length > 0)
            {
                return PCorePrimaryCpuSetIds;
            }
            return PCoreCpuSetIds;
        }

        public AffinityKind ClassifyAffinity(ulong mask)
        {
            if (mask == 0)
            {
                return AffinityKind.Unknown;
            }
            if (mask == AllCoreMask)
            {
                return AffinityKind.AllCores;
            }
            if (PCoreMask != 0 && mask == PCoreMask)
            {
                return AffinityKind.PCoreOnly;
            }
            if (PCorePrimaryMask != 0 && mask == PCorePrimaryMask)
            {
                return AffinityKind.PCorePrimary;
            }
            if (ECoreMask != 0 && mask == ECoreMask)
            {
                return AffinityKind.ECoreOnly;
            }
            return AffinityKind.Custom;
        }

        public string GetAffinityDisplayText(AffinityKind kind, ulong mask)
        {
            switch (kind)
            {
                case AffinityKind.PCoreOnly:
                    return "仅大核";
                case AffinityKind.PCorePrimary:
                    return "物理大核";
                case AffinityKind.ECoreOnly:
                    return "仅小核";
                case AffinityKind.AllCores:
                    return "全核默认";
                case AffinityKind.Custom:
                    return string.Format("0x{0:X}", mask);
                default:
                    return "受保护";
            }
        }

        public static string FormatIndexRanges(List<int> sortedIndices)
        {
            if (sortedIndices == null || sortedIndices.Count == 0)
            {
                return "无";
            }
            List<string> parts = new List<string>();
            int start = sortedIndices[0];
            int prev = start;
            for (int i = 1; i < sortedIndices.Count; i++)
            {
                int cur = sortedIndices[i];
                if (cur == prev + 1)
                {
                    prev = cur;
                }
                else
                {
                    parts.Add(start == prev ? start.ToString() : (start.ToString() + "-" + prev.ToString()));
                    start = cur;
                    prev = cur;
                }
            }
            parts.Add(start == prev ? start.ToString() : (start.ToString() + "-" + prev.ToString()));
            return string.Join(", ", parts.ToArray());
        }
    }
}
