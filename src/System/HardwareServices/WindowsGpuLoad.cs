using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Gpu;

namespace LiteMonitor.src.SystemServices
{
    // Owned by HardwareValueProvider, called only from its existing hardware worker/lock.
    // No extra timer, process, WMI subscription, or GPU library.
    internal sealed class WindowsGpuLoad : IDisposable
    {
        private const uint MoreData = 0x800007D2;
        private const uint FormatDouble = 0x00000200;
        private const uint MaxBuffer = 16 * 1024 * 1024;
        private const long RetryMs = 30000;
        private static readonly Guid DisplayArrival = new("1ca05180-a699-450a-9a0c-de4fbe3ddd89");
        private readonly GpuEngineAggregation _aggregation = new();
        private IHardware? _gpu;
        private GpuLuid? _luid;
        private IntPtr _query, _counter, _buffer;
        private uint _bufferSize;
        private long _retryAt;
        private int _emptySamples;
        private bool _primed, _disposed;
        private sealed record Reading(string Config, string Gpu, float? Value, string Source);
        private Reading? _reading;

        public float? Read(string? config)
        {
            var reading = Volatile.Read(ref _reading);
            return reading != null && string.Equals(reading.Config, config ?? "", StringComparison.OrdinalIgnoreCase)
                ? reading.Value : null;
        }

        public string Describe(string? config)
        {
            var reading = Volatile.Read(ref _reading);
            if (reading == null || !string.Equals(reading.Config, config ?? "", StringComparison.OrdinalIgnoreCase))
                return "GPU 负载：等待采样";
            return reading.Value is float value
                ? $"GPU 负载：{value:F1}% | {reading.Source} | {reading.Gpu}"
                : $"GPU 负载：不可用 | {reading.Gpu}";
        }

        public void Update(IHardware? gpu, IComputer computer, string? config, bool enabled, ISensor? fallback)
        {
            if (_disposed) return;
            if (!enabled || gpu == null)
            {
                if (_gpu != null || _query != IntPtr.Zero) Reset();
                Volatile.Write(ref _reading, enabled
                    ? new Reading(config ?? "", "未找到选定显卡", null, "不可用")
                    : null);
                return;
            }
            if (!ReferenceEquals(gpu, _gpu))
            {
                Reset();
                _gpu = gpu;
            }

            float? value = null;
            try
            {
                if (_query == IntPtr.Zero && Environment.TickCount64 >= _retryAt)
                {
                    _luid = ResolveAdapter(gpu, computer);
                    if (_luid.HasValue && PdhOpenQueryW(null, IntPtr.Zero, out _query) == 0 &&
                        PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _counter) == 0)
                    {
                        _primed = false;
                    }
                    else FailAndRetry();
                }

                if (_query != IntPtr.Zero && _luid.HasValue)
                {
                    if (PdhCollectQueryData(_query) != 0) FailAndRetry();
                    else if (!_primed) _primed = true; // percentage counters need two samples
                    else
                    {
                        value = ReadEngineArray(_luid.Value);
                        if (value.HasValue) _emptySamples = 0;
                        else if (++_emptySamples >= 3) FailAndRetry();
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                FailAndRetry();
            }

            string source = "Windows WDDM / PDH";
            if (!value.HasValue)
            {
                // Never use a sensor cached from another adapter (including automatic mode).
                if (fallback != null && ReferenceEquals(fallback.Hardware, gpu) &&
                    fallback.Value is float f && float.IsFinite(f) && f >= 0)
                {
                    value = Math.Clamp(f, 0, 100);
                    source = "LHM 回退：" + fallback.Name;
                }
                else
                {
                    source = "不可用";
                }
            }
            Volatile.Write(ref _reading, new Reading(config ?? "", gpu.Name, value, source));
        }

        private float? ReadEngineArray(GpuLuid luid)
        {
            uint size = _bufferSize;
            uint status = PdhGetFormattedCounterArrayW(_counter, FormatDouble, ref size, out uint count, _buffer);
            if (status == MoreData)
            {
                if (size == 0 || size > MaxBuffer) return null;
                // Reuse storage, with some headroom for newly created processes.
                uint capacity = Math.Min(MaxBuffer, Math.Max(size, size + size / 4));
                _buffer = _buffer == IntPtr.Zero
                    ? Marshal.AllocHGlobal((int)capacity)
                    : Marshal.ReAllocHGlobal(_buffer, (IntPtr)capacity);
                _bufferSize = capacity;
                size = capacity;
                status = PdhGetFormattedCounterArrayW(_counter, FormatDouble, ref size, out count, _buffer);
            }
            if (status != 0 || _buffer == IntPtr.Zero) return null;

            int stride = Marshal.SizeOf<FormattedItem>();
            if ((ulong)count * (uint)stride > _bufferSize) return null;
            _aggregation.Begin(luid);
            for (uint i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<FormattedItem>(IntPtr.Add(_buffer, checked((int)i * stride)));
                string? name = Marshal.PtrToStringUni(item.Name);
                if (name != null) _aggregation.Add(name, item.Value, item.Status == 0 || item.Status == 1);
            }
            return _aggregation.Result();
        }

        private static GpuLuid? ResolveAdapter(IHardware gpu, IComputer computer)
        {
            if (gpu is not GenericGpu generic || string.IsNullOrWhiteSpace(generic.DeviceId)) return null;
            string deviceId = generic.DeviceId;
            bool intel = gpu.HardwareType == HardwareType.GpuIntel;
            // Intel's PCI model identifier cannot distinguish two identical boards.
            if (computer.Hardware.Count(h => h is GenericGpu other &&
                string.Equals(other.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase)) != 1)
                return null;

            Guid guid = DisplayArrival;
            if (CM_Get_Device_Interface_List_SizeW(out uint chars, ref guid, null, 0) != 0 ||
                chars < 2 || chars > 1024 * 1024) return null;
            IntPtr list = Marshal.AllocHGlobal(checked((int)chars * 2));
            try
            {
                if (CM_Get_Device_Interface_ListW(ref guid, null, list, chars, 0) != 0) return null;
                string? all = Marshal.PtrToStringUni(list, (int)chars);
                if (all == null) return null;
                var matches = all.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                    .Where(path => GpuEngineAggregation.MatchesDevice(deviceId, path, intel))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (matches.Length != 1) return null;

                IntPtr pathPtr = Marshal.StringToHGlobalUni(matches[0]);
                try
                {
                    var open = new OpenAdapter { DeviceName = pathPtr };
                    if (D3DKMTOpenAdapterFromDeviceName(ref open) != 0) return null;
                    try { return new GpuLuid(open.HighPart, open.LowPart); }
                    finally
                    {
                        var close = new CloseAdapter { Handle = open.Handle };
                        D3DKMTCloseAdapter(ref close);
                    }
                }
                finally { Marshal.FreeHGlobal(pathPtr); }
            }
            finally { Marshal.FreeHGlobal(list); }
        }

        private void FailAndRetry()
        {
            CloseQuery();
            _luid = null;
            _retryAt = Environment.TickCount64 + RetryMs;
        }

        private void CloseQuery()
        {
            if (_query != IntPtr.Zero) PdhCloseQuery(_query);
            _query = _counter = IntPtr.Zero;
            _primed = false;
            _emptySamples = 0;
        }

        public void Reset()
        {
            CloseQuery();
            if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
            _bufferSize = 0;
            _gpu = null;
            _luid = null;
            _retryAt = 0;
            Volatile.Write(ref _reading, null);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Reset();
        }

        // x64 PDH_FMT_COUNTERVALUE_ITEM_W: pointer, DWORD CStatus, aligned double union.
        [StructLayout(LayoutKind.Sequential)]
        private struct FormattedItem
        {
            public IntPtr Name;
            public uint Status;
            public double Value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct OpenAdapter
        {
            public IntPtr DeviceName;
            public uint Handle;
            public uint LowPart;
            public uint HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CloseAdapter { public uint Handle; }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid guid, string? deviceId, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint CM_Get_Device_Interface_ListW(ref Guid guid, string? deviceId, IntPtr buffer, uint length, uint flags);
        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern int D3DKMTOpenAdapterFromDeviceName(ref OpenAdapter adapter);
        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern int D3DKMTCloseAdapter(ref CloseAdapter adapter);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint PdhOpenQueryW(string? source, IntPtr userData, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll", ExactSpelling = true)]
        private static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr items);
        [DllImport("pdh.dll", ExactSpelling = true)]
        private static extern uint PdhCloseQuery(IntPtr query);
    }
}
