using Lisah.API.Integrations.Quidax.Dtos;
using System.Globalization;
using System.Text.Json;
using static System.Net.WebRequestMethods;

namespace Lisah.API.Integrations.Quidax
{
    /// <summary>
    /// Typed client for the Quidax API. Auth is a Bearer secret key set once at startup
    /// (see AddHttpClient&lt;QuidaxService&gt; in Program.cs). Every call returns the unwrapped
    /// `data` payload or throws <see cref="QuidaxException"/>.
    /// </summary>
    public sealed class QuidaxService
    {
        private readonly HttpClient _http;
        private readonly ILogger<QuidaxService> _logger;
        private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
        {
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
        | System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
        };

        public QuidaxService(HttpClient http, ILogger<QuidaxService> logger)
        {
            _http = http;
            _logger = logger;
        }

        // ---- Sub-accounts (one per Lisah user) ----
        public Task<SubAccountData> CreateSubAccountAsync(CreateSubAccountRequest request, CancellationToken ct = default)
        {
            return PostAsync<CreateSubAccountRequest, SubAccountData>("users", request, ct);
        }

        // ---- Wallets ----
        public Task<IReadOnlyList<WalletData>> GetWalletsAsync(string quidaxUserId, CancellationToken ct = default)
        {
            return GetAsync<IReadOnlyList<WalletData>>($"users/{quidaxUserId}/wallets", ct);
        }

        public Task<WalletData> GetWalletAsync(string quidaxUserId, string currency, CancellationToken ct = default)
        {
            return GetAsync<WalletData>($"users/{quidaxUserId}/wallets/{currency}", ct);
        }

        // ---- Markets (read-only, no user context) ----
        public Task<IReadOnlyDictionary<string, MarketTickerEntry>> GetTickersAsync(CancellationToken ct = default)
        {
            return GetAsync<IReadOnlyDictionary<string, MarketTickerEntry>>("markets/tickers", ct);
        }

        public Task<MarketTickerEntry> GetTickerAsync(string market, CancellationToken ct = default)
        {
            return GetAsync<MarketTickerEntry>($"markets/tickers/{market}", ct);
        }

        // ---- Instant swap (buy/sell) ----
        public Task<SwapQuotationData> CreateSwapQuotationAsync(string quidaxUserId, CreateSwapRequest request, CancellationToken ct = default)
        {
            return PostAsync<CreateSwapRequest, SwapQuotationData>($"users/{quidaxUserId}/swap_quotation", request, ct);
        }

        public Task<SwapTransactionData> ConfirmSwapAsync(string quidaxUserId, string quotationId, CancellationToken ct = default)
        {
            return PostAsync<object?, SwapTransactionData>($"users/{quidaxUserId}/swap_quotation/{quotationId}/confirm", null, ct);
        }

        // ---------------- plumbing ----------------

        private async Task<TData> GetAsync<TData>(string path, CancellationToken ct)
        {
            using var response = await _http.GetAsync(path, ct);
            return await ReadEnvelopeAsync<TData>(response, ct);
        }

        private async Task<TData> PostAsync<TReq, TData>(string path, TReq? body, CancellationToken ct)
        {
            // PostAsJsonAsync sets Content-Type on the content automatically. For bodyless POSTs (confirm),
            // send an empty JSON object so the server always receives valid JSON.
            using var response = body is null
                ? await _http.PostAsync(path, new StringContent("{}", System.Text.Encoding.UTF8, "application/json"), ct)
                : await _http.PostAsJsonAsync(path, body, JsonOpts, ct);
            return await ReadEnvelopeAsync<TData>(response, ct);
        }

        private async Task<TData> ReadEnvelopeAsync<TData>(HttpResponseMessage response, CancellationToken ct)
        {
            var raw = await response.Content.ReadAsStringAsync(ct);

            // A Cloudflare/WAF challenge or any HTML means we did NOT reach the JSON API.
            if (raw.StartsWith("<", StringComparison.Ordinal))
            {
                _logger.LogError("Quidax returned non-JSON (status {Status}). Likely a WAF/IP block.", response.StatusCode);
                throw new QuidaxException("Provider returned a non-JSON response (possible WAF/IP block).", response.StatusCode, raw);
            }

            QuidaxEnvelope<TData>? envelope;
            try
            {
                envelope = JsonSerializer.Deserialize<QuidaxEnvelope<TData>>(raw, JsonOpts);
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Quidax returned unparseable body. Status {Status}. Body: {Body}", response.StatusCode, raw);
                throw new QuidaxException("Unexpected response from crypto provider.", response.StatusCode, raw, ex);
            }

            if (!response.IsSuccessStatusCode || envelope is null ||
                !string.Equals(envelope.Status, "success", StringComparison.OrdinalIgnoreCase))
            {
                var message = envelope?.Message ?? "Crypto provider error.";
                _logger.LogWarning("Quidax call failed. Status {Status}. Message: {Message}. Body: {Body}",
                    response.StatusCode, message, raw);
                throw new QuidaxException(message, response.StatusCode, raw);
            }

            if (envelope.Data is null)
                throw new QuidaxException("Crypto provider returned no data.", response.StatusCode, raw);

            return envelope.Data;
        }
    }
}


