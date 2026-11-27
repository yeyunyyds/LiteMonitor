using System;
using System.Collections.Generic;
using System.Linq;

namespace LiteMonitor.src.SystemServices.InfoService
{
    // Personal: time and currently retained exchange data only.
    public sealed class InfoService
    {
        public static InfoService Instance { get; } = new InfoService();
        private readonly Dictionary<string, string> _data = new();
        private readonly object _lock = new();
        private long _lastSecond = -1;
        private InfoService() { Update(); }
        public string GetValue(string key)
        {
            lock (_lock) return _data.TryGetValue(key, out var value) ? value : "";
        }
        public void InjectValue(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (_lock) _data[key] = value;
        }
        public void RemoveDataByPrefix(string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return;
            lock (_lock)
                foreach (var key in _data.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
                    _data.Remove(key);
        }
        public void Update()
        {
            var now = DateTime.Now;
            long second = now.Ticks / TimeSpan.TicksPerSecond;
            if (second == _lastSecond) return;
            _lastSecond = second;
            InjectValue("Time", now.ToString("ddd HH:mm:ss"));
        }
    }
}
