using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Serilog;
using Vortice.DXGI;

namespace opentuner.MediaSources.WbSdr
{
    // The load of this PC for the "Monitor" tab (#398): processor and memory, and per graphics card the load and video
    // memory, each also for OpenReceiver alone. The GPU values are the performance counters of Windows, as in the Task Manager.
    // Read() is called about once a second from a background thread.
    public sealed class PcLoad : IDisposable
    {
        public sealed class Gpu
        {
            public string Name = "";
            public string Key = "";                 // "luid_0x..._0x..." as in the names of the counter instances
            public double MemoryTotal;              // bytes
            public double Load = double.NaN, OwnLoad = double.NaN;          // %
            public double Memory = double.NaN, OwnMemory = double.NaN;      // bytes
        }

        public sealed class Values
        {
            public double Cpu = double.NaN, OwnCpu = double.NaN;            // % of all cores
            public double Memory, MemoryTotal, OwnMemory;                   // bytes
            public Gpu[] Gpus = new Gpu[0];
        }

        private const int MaxGpus = 2;
        private const uint PdhFormatDouble = 0x200, PdhMoreData = 0x800007D2;

        [StructLayout(LayoutKind.Sequential)] private struct CounterItem { public IntPtr Name; public uint Status; public double Value; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, Load;
            public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtended;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string source, IntPtr user_data, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user_data, out IntPtr counter);
        [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);
        [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        private readonly object _lock = new object();
        private readonly Gpu[] _adapters;
        private readonly string _own_prefix = "pid_" + Environment.ProcessId + "_";
        private IntPtr _query, _engines, _adapter_memory, _process_memory;
        private long _idle, _busy;
        private TimeSpan _own_time;
        private long _own_at;
        private bool _disposed;

        public PcLoad()
        {
            _adapters = Adapters();
            try
            {
                if (PdhOpenQueryW(null, IntPtr.Zero, out _query) == 0)
                {
                    PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _engines);
                    PdhAddEnglishCounterW(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out _adapter_memory);
                    PdhAddEnglishCounterW(_query, @"\GPU Process Memory(*)\Dedicated Usage", IntPtr.Zero, out _process_memory);
                    PdhCollectQueryData(_query);    // the load is the change between two collects
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "PC load: no performance counters");
                _query = IntPtr.Zero;
            }
        }

        // the graphics cards, the one with the most memory of its own first
        public IReadOnlyList<Gpu> Cards => _adapters;

        private static Gpu[] Adapters()
        {
            var found = new List<Gpu>();
            try
            {
                using (IDXGIFactory1 factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>())
                {
                    for (uint i = 0; factory.EnumAdapters1(i, out IDXGIAdapter1 adapter).Success; i++)
                    {
                        using (adapter)
                        {
                            AdapterDescription1 description = adapter.Description1;
                            if ((description.Flags & AdapterFlags.Software) != 0)
                                continue;
                            found.Add(new Gpu
                            {
                                Name = description.Description.Trim(),
                                Key = "luid_0x" + ((uint)description.Luid.HighPart).ToString("x8") + "_0x" + ((uint)description.Luid.LowPart).ToString("x8"),
                                MemoryTotal = (double)(ulong)(nuint)description.DedicatedVideoMemory
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "PC load: the graphics cards could not be listed");
            }
            return found.OrderByDescending(g => g.MemoryTotal).Take(MaxGpus).ToArray();
        }

        public Values Read()
        {
            lock (_lock)
            {
                var values = new Values();
                if (_disposed)
                    return values;

                if (GetSystemTimes(out long idle, out long kernel, out long user))     // kernel includes idle
                {
                    long busy = kernel + user;
                    if (_busy > 0 && busy > _busy)
                        values.Cpu = Math.Max(0, 100.0 * (1.0 - (double)(idle - _idle) / (busy - _busy)));
                    _idle = idle;
                    _busy = busy;
                }

                using (Process process = Process.GetCurrentProcess())
                {
                    TimeSpan time = process.TotalProcessorTime;
                    long now = Environment.TickCount64;
                    if (_own_at > 0 && now > _own_at)
                        values.OwnCpu = (time - _own_time).TotalMilliseconds * 100 / (now - _own_at) / Environment.ProcessorCount;
                    _own_time = time;
                    _own_at = now;
                    values.OwnMemory = process.WorkingSet64;
                }

                var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
                if (GlobalMemoryStatusEx(ref memory))
                {
                    values.MemoryTotal = memory.TotalPhysical;
                    values.Memory = memory.TotalPhysical - memory.AvailablePhysical;
                }

                ReadGpus();
                values.Gpus = _adapters.Select(g => new Gpu
                {
                    Name = g.Name, Key = g.Key, MemoryTotal = g.MemoryTotal, Load = g.Load, OwnLoad = g.OwnLoad, Memory = g.Memory, OwnMemory = g.OwnMemory
                }).ToArray();
                return values;
            }
        }

        private void ReadGpus()
        {
            if (_query == IntPtr.Zero || PdhCollectQueryData(_query) != 0)
                return;

            var engines = Items(_engines);
            var adapter_memory = Items(_adapter_memory);
            var process_memory = Items(_process_memory);

            foreach (Gpu gpu in _adapters)
            {
                // per engine the sum over all programs, the load of the card is its busiest engine (as the Task Manager counts it)
                var own_engines = engines.Where(e => e.name.IndexOf(gpu.Key, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                Func<IEnumerable<(string name, double value)>, double> busiest = list => list
                    .GroupBy(e => e.name.Substring(e.name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase)))
                    .Select(g => g.Sum(e => e.value)).DefaultIfEmpty(0).Max();
                gpu.Load = engines.Count == 0 ? double.NaN : Math.Min(100, busiest(own_engines));
                gpu.OwnLoad = engines.Count == 0 ? double.NaN : Math.Min(100, busiest(own_engines.Where(e => e.name.StartsWith(_own_prefix))));

                var card = adapter_memory.Where(m => m.name.StartsWith(gpu.Key, StringComparison.OrdinalIgnoreCase)).ToList();
                gpu.Memory = card.Count == 0 ? double.NaN : card.Sum(m => m.value);
                gpu.OwnMemory = card.Count == 0 ? double.NaN : process_memory
                    .Where(m => m.name.StartsWith(_own_prefix) && m.name.IndexOf(gpu.Key, StringComparison.OrdinalIgnoreCase) >= 0).Sum(m => m.value);
            }
        }

        private static List<(string name, double value)> Items(IntPtr counter)
        {
            var items = new List<(string, double)>();
            uint size = 0;
            if (counter == IntPtr.Zero || PdhGetFormattedCounterArrayW(counter, PdhFormatDouble, ref size, out uint count, IntPtr.Zero) != PdhMoreData || size == 0)
                return items;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(counter, PdhFormatDouble, ref size, out count, buffer) != 0)
                    return items;
                int step = Marshal.SizeOf<CounterItem>();
                for (int i = 0; i < count; i++)
                {
                    CounterItem item = Marshal.PtrToStructure<CounterItem>(buffer + i * step);
                    if (item.Status <= 1)       // valid or new data
                        items.Add((Marshal.PtrToStringUni(item.Name), item.Value));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            return items;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _disposed = true;
                if (_query != IntPtr.Zero)
                    PdhCloseQuery(_query);
                _query = IntPtr.Zero;
            }
        }
    }
}
