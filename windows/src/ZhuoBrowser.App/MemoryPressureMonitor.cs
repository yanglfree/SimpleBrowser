using System.Runtime.InteropServices;
using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.App;

/// <summary>
/// Maps Windows physical-memory availability onto the same Nominal/Warning/Critical levels macOS
/// reports, so <see cref="TabResidencyPolicy"/> can derate under real pressure. Resident mode only
/// reacts to Critical; the opt-in memory saver starts evicting at Warning.
/// </summary>
public static class MemoryPressureMonitor
{
    public static MemoryPressureLevel Sample()
    {
        try
        {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (!GlobalMemoryStatusEx(ref status))
            {
                return MemoryPressureLevel.Nominal;
            }

            var usedPercent = status.TotalPhys == 0
                ? 0
                : 100.0 * (status.TotalPhys - status.AvailPhys) / status.TotalPhys;

            return usedPercent switch
            {
                >= 92 => MemoryPressureLevel.Critical,
                >= 82 => MemoryPressureLevel.Warning,
                _ => MemoryPressureLevel.Nominal,
            };
        }
        catch (Exception)
        {
            return MemoryPressureLevel.Nominal;
        }
    }

    public static string Describe()
    {
        try
        {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (!GlobalMemoryStatusEx(ref status) || status.TotalPhys == 0)
            {
                return "内存状态未知";
            }

            var freeGb = status.AvailPhys / 1024.0 / 1024.0 / 1024.0;
            var totalGb = status.TotalPhys / 1024.0 / 1024.0 / 1024.0;
            return $"{freeGb:0.0} / {totalGb:0.0} GB 可用";
        }
        catch (Exception)
        {
            return "内存状态未知";
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
