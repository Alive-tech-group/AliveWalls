using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AliveWall.Core.Native;

/// <summary>
/// Ensures every child process (mpv.exe, embedded wallpaper apps) is killed
/// automatically by Windows when AliveWall exits or crashes.
/// </summary>
public sealed class ChildProcessJob : IDisposable
{
    private static readonly Lazy<ChildProcessJob> _instance = new(() => new ChildProcessJob());
    public static ChildProcessJob Instance => _instance.Value;

    private IntPtr _jobHandle;

    private ChildProcessJob()
    {
        _jobHandle = Win32.CreateJobObject(IntPtr.Zero, null);
        if (_jobHandle == IntPtr.Zero) return;

        var info = new Win32.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = Win32.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;

        int size = Marshal.SizeOf<Win32.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        Win32.SetInformationJobObject(_jobHandle, Win32.JobObjectExtendedLimitInformation, ref info, (uint)size);
    }

    public void AddProcess(Process process)
    {
        if (_jobHandle == IntPtr.Zero) return;
        try
        {
            if (!process.HasExited)
                Win32.AssignProcessToJobObject(_jobHandle, process.Handle);
        }
        catch
        {
            // Ignore if process already exited or access denied
        }
    }

    public void Dispose()
    {
        if (_jobHandle != IntPtr.Zero)
        {
            Win32.CloseHandle(_jobHandle);
            _jobHandle = IntPtr.Zero;
        }
    }
}
