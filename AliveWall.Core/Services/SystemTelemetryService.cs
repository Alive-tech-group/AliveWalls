using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace AliveWall.Core.Services;

/// <summary>
/// Emits Lively-compatible livelySystemInformation JSON every second when subscribed.
/// </summary>
public sealed class SystemTelemetryService : IDisposable
{
    private System.Threading.Timer? _timer;
    private PerformanceCounter? _cpuCounter;
    private readonly string _cpuName;
    private readonly long _totalRamMb;
    private long _prevBytesRecv;
    private long _prevBytesSent;
    private long _prevTimestamp;
    private bool _running;

    public bool IsRunning => _running;
    public event Action<string>? TelemetryUpdated;

    public SystemTelemetryService()
    {
        _cpuName = ReadCpuName();
        _totalRamMb = ReadTotalRamMb();
    }

    public void Start()
    {
        if (_running) return;
        _running = true;

        try
        {
            _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
            _ = _cpuCounter.NextValue(); // prime counter
        }
        catch
        {
            _cpuCounter = null;
        }

        (_prevBytesRecv, _prevBytesSent) = ReadNetworkBytes();
        _prevTimestamp = Environment.TickCount64;
        _timer = new System.Threading.Timer(_ => Emit(), null, 500, 1000);
    }

    public void Stop()
    {
        _running = false;
        _timer?.Dispose();
        _timer = null;
        _cpuCounter?.Dispose();
        _cpuCounter = null;
    }

    private void Emit()
    {
        if (!_running) return;

        float cpuPct = 0f;
        try
        {
            if (_cpuCounter is not null)
                cpuPct = Math.Clamp(_cpuCounter.NextValue(), 0f, 100f);
        }
        catch { cpuPct = 0f; }

        long availRamMb = ReadAvailableRamMb();
        long usedRamMb = Math.Max(0, _totalRamMb - availRamMb);

        var (recv, sent) = ReadNetworkBytes();
        long now = Environment.TickCount64;
        double dt = Math.Max(0.25, (now - _prevTimestamp) / 1000.0);
        double downBytesPerSec = Math.Max(0, (recv - _prevBytesRecv) / dt);
        double upBytesPerSec = Math.Max(0, (sent - _prevBytesSent) / dt);
        _prevBytesRecv = recv;
        _prevBytesSent = sent;
        _prevTimestamp = now;

        var payload = new
        {
            NameCpu = _cpuName,
            CurrentCpu = Math.Round(cpuPct, 1),
            TotalRam = _totalRamMb,
            CurrentRam = availRamMb,
            UsedRam = usedRamMb,
            CurrentRamPercent = _totalRamMb > 0 ? Math.Round(usedRamMb * 100.0 / _totalRamMb, 1) : 0,
            CurrentNetDown = Math.Round(downBytesPerSec, 0),
            CurrentNetUp = Math.Round(upBytesPerSec, 0)
        };

        TelemetryUpdated?.Invoke(JsonSerializer.Serialize(payload));
    }

    private static string ReadCpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return key?.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? Environment.ProcessorCount + "-Core CPU";
        }
        catch
        {
            return $"{Environment.ProcessorCount}-Core CPU";
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MEMORYSTATUSEX
    {
        public uint dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>();
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

    private static long ReadTotalRamMb()
    {
        var mem = new MEMORYSTATUSEX();
        return GlobalMemoryStatusEx(mem) ? (long)(mem.ullTotalPhys / (1024 * 1024)) : 16384;
    }

    private static long ReadAvailableRamMb()
    {
        var mem = new MEMORYSTATUSEX();
        return GlobalMemoryStatusEx(mem) ? (long)(mem.ullAvailPhys / (1024 * 1024)) : 0;
    }

    private static (long Recv, long Sent) ReadNetworkBytes()
    {
        long recv = 0, sent = 0;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var stats = ni.GetIPv4Statistics();
                recv += stats.BytesReceived;
                sent += stats.BytesSent;
            }
        }
        catch { }
        return (recv, sent);
    }

    public void Dispose() => Stop();
}
