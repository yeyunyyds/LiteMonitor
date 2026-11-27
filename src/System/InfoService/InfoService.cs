using System;

namespace LiteMonitor.src.SystemServices.InfoService
{
    public sealed class InfoService
    {
        public static InfoService Instance { get; } = new InfoService();
        private readonly ExchangeRateService _exchange = new();
        private string _time = "";
        private long _lastSecond = -1;
        private InfoService() { Update(); }

        // Preserve the existing panel's metric key and formatting contract.
        public string GetValue(string key) => key switch
        {
            "Time" => _time,
            "Exchange.0.rate" => _exchange.Value,
            "PROP.Label.DASH.Exchange.0.rate" => "USD/CNY",
            "PROP.ShortLabel.DASH.Exchange.0.rate" => "USD/CNY",
            _ => ""
        };

        public void Update()
        {
            var now = DateTime.Now;
            long second = now.Ticks / TimeSpan.TicksPerSecond;
            if (second != _lastSecond)
            {
                _lastSecond = second;
                _time = now.ToString("ddd HH:mm:ss");
            }
            _exchange.Tick();
        }
    }
}
