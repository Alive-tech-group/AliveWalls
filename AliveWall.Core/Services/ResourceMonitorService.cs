using System.Diagnostics;
using System.Runtime.InteropServices;
using AliveWall.Core.Native;

namespace AliveWall.Core.Services;

public sealed record ResourceUsageSnapshot(double CpuPercent, double MemoryMb, int ProcessCount);

/// <summary>
/// Measures real-time CPU % and RAM (WorkingSet MB) consumed by active wallpaper hosts
/// (and their descendant WebView2 renderer/GPU child processes) using Toolhelp32 snapshots.
/// </summary>
public sealed class ResourceMonitorService : IDisposable
{
    private readonly object _lock = new();
    private readonly Dictionary<int, TimeSpan> _prevCpuTimes = new();
    private HashSet<int> _rootPids = new();
    private System.Threading.Timer? _timer;
    private long _lastSampleTick;
    private bool _enabled = true;
    private bool _disposed;

    public ResourceUsageSnapshot Latest { get; private set; } = new(0, 0, 0);
    public event Action<ResourceUsageSnapshot>? Updated;

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (enabled && _timer is null && !_disposed)
        {
            _lastSampleTick = Environment.TickCount64;
            _timer = new System.Threading.Timer(_ => Sample(), null, 800, 2000);
        }
        else if (!enabled)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    public void SetTrackedProcessIds(IEnumerable<int> rootPids)
    {
        lock (_lock)
        {
            _rootPids = rootPids.Where(p => p > 0).ToHashSet();
        }
    }

    public ResourceUsageSnapshot SampleNow() => Sample();

    private ResourceUsageSnapshot Sample()
    {
        if (_disposed || !_enabled) return Latest;

        HashSet<int> roots;
        lock (_lock)
        {
            roots = [.. _rootPids];
        }

        if (roots.Count == 0)
        {
            var zero = new ResourceUsageSnapshot(0, 0, 0);
            Latest = zero;
            Updated?.Invoke(zero);
            return zero;
        }

        var allPids = ExpandProcessTree(roots);
        long nowTick = Environment.TickCount64;
        double elapsedMs = Math.Max(200.0, nowTick - _lastSampleTick);
        _lastSampleTick = nowTick;

        double totalCpuMs = 0;
        long totalMemoryBytes = 0;
        var nextTimes = new Dictionary<int, TimeSpan>(allPids.Count);

        foreach (int pid in allPids)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                if (proc.HasExited) continue;

                totalMemoryBytes += proc.WorkingSet64;
                var cpu = proc.TotalProcessorTime;
                nextTimes[pid] = cpu;

                if (_prevCpuTimes.TryGetValue(pid, out var prevCpu))
                {
                    double delta = (cpu - prevCpu).TotalMilliseconds;
                    if (delta > 0) totalCpuMs += delta;
                }
            }
            catch { }
        }

        lock (_lock)
        {
            _prevCpuTimes.Clear();
            foreach (var kv in nextTimes)
                _prevCpuTimes[kv.Key] = kv.Value;
        }

        double cpuPct = Math.Clamp(totalCpuMs / (elapsedMs * Math.Max(1, Environment.ProcessorCount)) * 100.0, 0, 100);
        double ramMb = totalMemoryBytes / (1024.0 * 1024.0);
        var snap = new ResourceUsageSnapshot(Math.Round(cpuPct, 1), Math.Round(ramMb, 0), nextTimes.Count);
        Latest = snap;
        Updated?.Invoke(snap);
        return snap;
    }

    private static HashSet<int> ExpandProcessTree(HashSet<int> rootPids)
    {
        var result = new HashSet<int>(rootPids);
        var childrenByParent = new Dictionary<int, List<int>>();

        IntPtr snap = Win32.CreateToolhelp32Snapshot(Win32.TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1))
            return result;

        try
        {
            var entry = new Win32.PROCESSENTRY32
            {
                dwSize = (uint)Marshal.SizeOf<Win32.PROCESSENTRY32>()
            };

            if (Win32.Process32First(snap, ref entry))
            {
                do
                {
                    int parent = (int)entry.th32ParentProcessID;
                    int pid = (int)entry.th32ProcessID;
                    if (!childrenByParent.TryGetValue(parent, out var list))
                    {
                        list = [];
                        childrenByParent[parent] = list;
                    }
                    list.Add(pid);
                }
                while (Win32.Process32Next(snap, ref entry));
            }
        }
        finally
        {
            Win32.CloseHandle(snap);
        }

        var queue = new Queue<int>(rootPids);
        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            if (!childrenByParent.TryGetValue(cur, out var kids)) continue;
            foreach (int kid in kids)
            {
                if (result.Add(kid))
                    queue.Enqueue(kid);
            }
        }

        return result;
    }

    public void Dispose()
    {
        _disposed = true;
        _timer?.Dispose();
        _timer = null;
    }
}
