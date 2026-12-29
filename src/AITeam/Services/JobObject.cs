using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AITeam.Services;

/// <summary>
/// Windows Job Object: khi đóng, hoặc khi ứng dụng bị tắt đột ngột, mọi tiến trình bên trong đều kết thúc.
/// </summary>
internal sealed class JobObject : IDisposable
{
    private const int ExtendedLimitInformation = 9;
    private const int ProcessIdList = 3;
    private const uint KillOnClose = 0x2000;
    private const uint SilentBreakaway = 0x1000;

    private nint _handle;
    private readonly Lock _gate = new();

    /// <param name="releaseChildren">
    /// True: tiến trình cháu không bị giữ trong job. Dùng khi đăng nhập, để không tắt nhầm trình duyệt mà CLI vừa mở.
    /// </param>
    public JobObject(bool releaseChildren)
    {
        _handle = CreateJobObject(0, null);
        if (_handle == 0) throw new Win32Exception();

        var info = new ExtendedLimits();
        info.Basic.LimitFlags = KillOnClose | (releaseChildren ? SilentBreakaway : 0);
        if (!SetInformationJobObject(_handle, ExtendedLimitInformation, ref info, (uint)Marshal.SizeOf<ExtendedLimits>()))
        {
            var error = new Win32Exception();
            Dispose();
            throw error;
        }
    }

    public void Add(Process process)
    {
        if (!AssignProcessToJobObject(_handle, process.Handle)) throw new Win32Exception();
    }

    /// <summary>Tiến trình này có do ứng dụng mở, trực tiếp hay gián tiếp, không.</summary>
    public bool Contains(int processId)
    {
        var process = OpenProcess(QueryLimited, false, processId);
        if (process == 0) return false;
        try { return IsProcessInJob(process, _handle, out var inside) && inside; }
        finally { CloseHandle(process); }
    }

    public void Terminate()
    {
        lock (_gate)
            if (_handle != 0) TerminateJobObject(_handle, 1);
    }

    /// <summary>Tắt mọi tiến trình và chờ (tối đa 5 giây) đến khi tất cả đã thoát hẳn, để file được nhả ra.</summary>
    public async Task TerminateAndWaitAsync()
    {
        var running = OpenProcesses();
        Terminate();
        try
        {
            await Task.WhenAny(Task.WhenAll(running.Select(p => p.WaitForExitAsync())), Task.Delay(5000));
        }
        finally
        {
            foreach (var process in running) process.Dispose();
        }
    }

    private List<Process> OpenProcesses()
    {
        const int capacity = 512;
        var size = 8 + capacity * nint.Size; // hai số đếm 32-bit, sau đó là danh sách mã tiến trình
        var buffer = Marshal.AllocHGlobal(size);
        var result = new List<Process>();
        try
        {
            lock (_gate)
                if (_handle == 0 || !QueryInformationJobObject(_handle, ProcessIdList, buffer, (uint)size, 0)) return result;
            var count = Marshal.ReadInt32(buffer, 4);
            for (var i = 0; i < count; i++)
            {
                Process? process = null;
                try
                {
                    process = Process.GetProcessById((int)Marshal.ReadIntPtr(buffer, 8 + i * nint.Size));
                    _ = process.SafeHandle; // giữ handle ngay, tránh nhầm khi Windows dùng lại mã tiến trình
                    result.Add(process);
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
                {
                    process?.Dispose(); // vừa thoát
                }
            }
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_handle != 0) CloseHandle(_handle);
            _handle = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateJobObjectW")]
    private static extern nint CreateJobObject(nint attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(nint job, int infoClass, ref ExtendedLimits info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(nint job, int infoClass, nint info, uint length, nint returned);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(nint job, uint exitCode);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    private const uint QueryLimited = 0x1000;

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll")]
    private static extern bool IsProcessInJob(nint process, nint job, out bool inside);
}
