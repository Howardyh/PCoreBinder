using System;
using System.Runtime.InteropServices;

namespace PCoreBinder
{
    public sealed class PowerPlanInfo
    {
        public Guid SchemeGuid { get; set; }
        public string FriendlyName { get; set; }
        public string BadgeKind { get; set; }
    }

    public static class PowerPlanService
    {
        private static readonly Guid Balanced = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        private static readonly Guid HighPerformance = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        private static readonly Guid Ultimate = new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");
        private static readonly Guid Saver = new Guid("a1841308-3541-4fab-bc81-f71556f20b4a");

        public static PowerPlanInfo GetActivePowerPlan()
        {
            IntPtr ptr = IntPtr.Zero;
            Guid scheme;
            try
            {
                if (NativeMethods.PowerGetActiveScheme(IntPtr.Zero, out ptr) != NativeMethods.ERROR_SUCCESS ||
                    ptr == IntPtr.Zero)
                    return ResolvePlanMeta(Guid.Empty, null);
                scheme = (Guid)Marshal.PtrToStructure(ptr, typeof(Guid));
            }
            finally
            {
                if (ptr != IntPtr.Zero) NativeMethods.LocalFree(ptr);
            }
            return ResolvePlanMeta(scheme, ReadFriendlyName(scheme));
        }

        private static string ReadFriendlyName(Guid scheme)
        {
            uint size = 0;
            uint status = NativeMethods.PowerReadFriendlyName(IntPtr.Zero, ref scheme,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
            if ((status != NativeMethods.ERROR_SUCCESS && status != NativeMethods.ERROR_MORE_DATA) ||
                size < 2 || size > int.MaxValue) return null;

            int capacity = (int)size;
            IntPtr buffer = Marshal.AllocHGlobal(capacity);
            try
            {
                status = NativeMethods.PowerReadFriendlyName(IntPtr.Zero, ref scheme,
                    IntPtr.Zero, IntPtr.Zero, buffer, ref size);
                if (status != NativeMethods.ERROR_SUCCESS || size > capacity || size % 2 != 0) return null;
                return Marshal.PtrToStringUni(buffer, (int)size / 2).TrimEnd('\0');
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        internal static PowerPlanInfo ResolvePlanMeta(Guid schemeGuid, string rawName)
        {
            string name = (rawName ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                if (schemeGuid == Balanced) name = "平衡";
                else if (schemeGuid == HighPerformance) name = "高性能";
                else if (schemeGuid == Ultimate) name = "卓越性能";
                else if (schemeGuid == Saver) name = "节能";
                else name = schemeGuid == Guid.Empty ? "无法读取" : "自定义计划";
            }

            string kind = "accent";
            if (schemeGuid == Ultimate || name.Contains("卓越") ||
                name.IndexOf("Ultimate", StringComparison.OrdinalIgnoreCase) >= 0)
                kind = "pcore";
            else if (schemeGuid == Saver || name.Contains("节能") ||
                name.IndexOf("Saver", StringComparison.OrdinalIgnoreCase) >= 0)
                kind = "shield";
            return new PowerPlanInfo { SchemeGuid = schemeGuid, FriendlyName = name, BadgeKind = kind };
        }
    }
}
