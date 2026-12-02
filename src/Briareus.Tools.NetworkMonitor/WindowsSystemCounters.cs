using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Reads local Windows CPU, physical memory, and system-drive statistics.</summary>
internal static class WindowsSystemCounters
{
    /// <summary>Reads the cumulative idle, kernel, and user CPU times reported by Windows.</summary>
    internal static WindowsCpuTicks? ReadCpu()
    {
        if (!OperatingSystem.IsWindows() || !GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return null;
        }

        return new WindowsCpuTicks(ToTicks(idle), ToTicks(kernel), ToTicks(user));
    }

    /// <summary>Calculates CPU use from the difference between two cumulative measurements.</summary>
    internal static double? CalculateCpuPercent(WindowsCpuTicks? prior, WindowsCpuTicks current)
    {
        if (prior is not { } previous || current.Kernel < previous.Kernel ||
            current.User < previous.User || current.Idle < previous.Idle)
        {
            return null;
        }

        var kernel = current.Kernel - previous.Kernel;
        var idle = current.Idle - previous.Idle;
        var total = (double)kernel + (current.User - previous.User);
        return total > 0 && idle <= kernel ? (total - idle) / total * 100 : null;
    }

    /// <summary>Gets the share of physical memory currently in use.</summary>
    internal static double? ReadMemoryPercent()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var status = new NativeMemoryStatus { Length = (uint)Marshal.SizeOf<NativeMemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) && status.MemoryLoad <= 100 ? status.MemoryLoad : null;
    }

    /// <summary>Gets the share of used capacity on the volume containing Windows.</summary>
    internal static double? ReadSystemDiskPercent()
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory);
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        try
        {
            var drive = new DriveInfo(root);
            var capacity = drive.TotalSize;
            return capacity > 0 ? Math.Clamp((1 - drive.TotalFreeSpace / (double)capacity) * 100, 0, 100) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Joins the high and low halves of a native CPU time value.</summary>
    private static ulong ToTicks(FILETIME time) => (ulong)(uint)time.dwHighDateTime << 32 | (uint)time.dwLowDateTime;

    /// <summary>Gets the current Windows CPU timing totals.</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    /// <summary>Gets the current Windows memory statistics.</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref NativeMemoryStatus buffer);

    /// <summary>Mirrors the native Windows MEMORYSTATUSEX structure.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }
}

/// <summary>Represents cumulative Windows CPU times measured in 100-nanosecond ticks.</summary>
/// <param name="Idle">Time while processors were idle.</param>
/// <param name="Kernel">Kernel time, including idle time.</param>
/// <param name="User">Time spent executing user-mode code.</param>
internal readonly record struct WindowsCpuTicks(ulong Idle, ulong Kernel, ulong User);
