using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LiteMonitor.src.SystemServices.InfoService
{
    // The existing Frankfurter USD/CNY source; no plugin runtime or separate timer.
    internal sealed class ExchangeRateService
    {
        private const string Url = "https://api.frankfurter.app/latest?from=USD&to=CNY";
        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
        private string _value = "...";
        private long _nextRefresh;
        private int _running;
        public string Value => Volatile.Read(ref _value);

        public void Tick()
        {
            if (Environment.TickCount64 < Interlocked.Read(ref _nextRefresh)) return;
            if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) return;
            _ = RefreshAsync();
        }

        private async Task RefreshAsync()
        {
            try
            {
                var json = await _http.GetStringAsync(Url).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("rates", out var rates) &&
                    rates.ValueKind == JsonValueKind.Object &&
                    rates.TryGetProperty("CNY", out var rate) &&
                    rate.ValueKind == JsonValueKind.Number &&
                    rate.TryGetDecimal(out var number) && number > 0)
                {
                    Volatile.Write(ref _value, rate.GetRawText());
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                // Keep the last valid rate. Never block hardware sampling on network errors.
            }
            finally
            {
                Interlocked.Exchange(ref _nextRefresh, Environment.TickCount64 + 60000);
                Volatile.Write(ref _running, 0);
            }
        }
    }
}
