using System;
using System.Collections.Generic;
using System.Globalization;

namespace LiteMonitor.src.SystemServices
{
    internal readonly record struct GpuLuid(uint High, uint Low);

    // Windows GPU Engine counters are per process, not per adapter.
    // Sum processes on each physical engine; never sum different engines.
    internal sealed class GpuEngineAggregation
    {
        private readonly Dictionary<uint, double> _engines = new();
        private GpuLuid _adapter;
        private uint? _physicalIndex;
        private bool _ambiguous;

        public void Begin(GpuLuid adapter)
        {
            _adapter = adapter;
            _physicalIndex = null;
            _ambiguous = false;
            _engines.Clear();
        }

        public void Add(string name, double value, bool valid)
        {
            if (!TryParse(name, out var luid, out uint phys, out uint engine) || luid != _adapter)
                return;
            if (_physicalIndex.HasValue && _physicalIndex.Value != phys)
                _ambiguous = true;
            _physicalIndex = phys;
            if (!valid || !double.IsFinite(value) || value < 0)
                return;
            _engines.TryGetValue(engine, out double total);
            _engines[engine] = total + value;
        }

        public float? Result()
        {
            if (_ambiguous || _engines.Count == 0) return null;
            double max = 0;
            foreach (double value in _engines.Values) max = Math.Max(max, value);
            return (float)Math.Clamp(max, 0, 100);
        }

        internal static bool TryParse(string name, out GpuLuid luid, out uint phys, out uint engine)
        {
            luid = default;
            phys = engine = 0;
            ReadOnlySpan<char> s = name.AsSpan();
            if (!Consume(ref s, "pid_") || !ReadUInt(ref s, out _) ||
                !Consume(ref s, "luid_") || !ReadHex(ref s, out uint high) ||
                !ReadHex(ref s, out uint low) ||
                !Consume(ref s, "phys_") || !ReadUInt(ref s, out phys) ||
                !Consume(ref s, "eng_") || !ReadUInt(ref s, out engine) ||
                !Consume(ref s, "engtype_") || s.IsEmpty)
                return false;
            luid = new GpuLuid(high, low);
            return true;
        }

        private static bool Consume(ref ReadOnlySpan<char> s, string prefix)
        {
            if (!s.StartsWith(prefix.AsSpan(), StringComparison.OrdinalIgnoreCase)) return false;
            s = s[prefix.Length..];
            return true;
        }

        private static bool ReadUInt(ref ReadOnlySpan<char> s, out uint value)
            => ReadToken(ref s, NumberStyles.None, out value);

        private static bool ReadHex(ref ReadOnlySpan<char> s, out uint value)
        {
            value = 0;
            return Consume(ref s, "0x") && ReadToken(ref s, NumberStyles.AllowHexSpecifier, out value);
        }

        private static bool ReadToken(ref ReadOnlySpan<char> s, NumberStyles style, out uint value)
        {
            value = 0;
            int end = s.IndexOf('_');
            if (end <= 0 || !uint.TryParse(s[..end], style, CultureInfo.InvariantCulture, out value))
                return false;
            s = s[(end + 1)..];
            return true;
        }

        // LHM v0.9.6 Intel discrete GPUs expose a PCI device ID (0xE20B, etc.),
        // whereas most other adapters expose their PnP instance ID.
        internal static bool MatchesDevice(string deviceId, string interfacePath, bool intel)
        {
            if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(interfacePath))
                return false;
            string actual = Normalize(interfacePath);
            string wanted = Normalize(deviceId);
            if (intel && wanted.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                uint.TryParse(wanted.AsSpan(2), NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture, out uint pci) && pci > 0 && pci <= 0xffff)
            {
                string prefix = $"PCI\\VEN_8086&DEV_{pci:X4}";
                return actual.StartsWith(prefix + "&", StringComparison.OrdinalIgnoreCase) ||
                       actual.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase);
            }

            // Accept a full PnP instance or a hardware-ID prefix only at a component boundary.
            // The caller requires exactly one matching present interface.
            return string.Equals(actual, wanted, StringComparison.OrdinalIgnoreCase) ||
                   actual.StartsWith(wanted + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private static string Normalize(string id)
        {
            id = id.Trim();
            if (id.StartsWith(@"\\?\", StringComparison.Ordinal)) id = id[4..];
            int suffix = id.LastIndexOf("#{", StringComparison.Ordinal);
            if (suffix >= 0 && id.EndsWith("}", StringComparison.Ordinal)) id = id[..suffix];
            return id.Replace('#', '\\').TrimEnd('\\');
        }
    }
}
