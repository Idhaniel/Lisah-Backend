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

        // ---- Master account ----

        private static SubAccountData? _cachedMaster; // process-wide; the master identity never changes

        /// <summary>
        /// The parent/master account (GET /users/me). Its id is the fund_uid target when sweeping
        /// NGN out of sub-accounts. Cached for the process lifetime.
        /// </summary>
        public async Task<SubAccountData> GetMasterAccountAsync(CancellationToken ct = default)
        {
            if (_cachedMaster is not null) return _cachedMaster;
            var master = await GetAsync<SubAccountData>("users/me", ct);
            _cachedMaster = master;
            return master;
        }

        // ---- Withdrawals / internal transfers ----

        /// <summary>
        /// POST /users/{user_id}/withdraws. With fund_uid = a Quidax user id this is an INTERNAL
        /// transfer (instant, off-chain): master→sub delivers bought crypto; sub→master sweeps sell
        /// proceeds. Finality is confirmed by withdraw.successful / withdraw.rejected webhooks, but
        /// internal moves settle in seconds. `reference` is unique — safe to retry.
        /// </summary>
        public Task<WithdrawalData> CreateWithdrawalAsync(string quidaxUserId, CreateWithdrawalRequest request, CancellationToken ct = default)
        {
            return PostAsync<CreateWithdrawalRequest, WithdrawalData>($"users/{quidaxUserId}/withdraws", request, ct);
        }

        public Task<WithdrawalData> GetWithdrawalAsync(string quidaxUserId, string withdrawalId, CancellationToken ct = default)
        {
            return GetAsync<WithdrawalData>($"users/{quidaxUserId}/withdraws/{withdrawalId}", ct);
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

        /// <summary>
        /// Refreshes an expired/expiring instant swap quotation (quotes are only valid ~15s).
        /// Docs: POST /users/{user_id}/swap_quotation/{quotation_id}/refresh.
        /// </summary>
        public Task<SwapQuotationData> RefreshSwapQuotationAsync(string quidaxUserId, string quotationId, CancellationToken ct = default)
        {
            return PostAsync<object?, SwapQuotationData>($"users/{quidaxUserId}/swap_quotation/{quotationId}/refresh", null, ct);
        }

        /// <summary>
        /// Authoritative state of a swap. The docs explicitly recommend re-querying before giving
        /// value on a webhook ("Verify Events by Re-querying") — this is that call.
        /// </summary>
        public Task<SwapTransactionData> GetSwapTransactionAsync(string quidaxUserId, string swapTransactionId, CancellationToken ct = default)
        {
            return GetAsync<SwapTransactionData>($"users/{quidaxUserId}/swap_transactions/{swapTransactionId}", ct);
        }

        public Task<IReadOnlyList<SwapTransactionData>> GetSwapTransactionsAsync(string quidaxUserId, CancellationToken ct = default)
        {
            return GetAsync<IReadOnlyList<SwapTransactionData>>($"users/{quidaxUserId}/swap_transactions", ct);
        }

        // ---- Order book (limit & market orders) ----

        /// <summary>
        /// Places a limit or market order: POST /users/{user_id}/orders.
        /// ord_type "limit" requires price; "market" must omit it. volume is in BASE units.
        /// Response status starts at "wait"; final state ("done"/"cancel") arrives via
        /// the order.done / order.cancelled webhooks.
        /// </summary>
        public Task<OrderData> CreateOrderAsync(string quidaxUserId, CreateOrderRequest request, CancellationToken ct = default)
        {
            return PostAsync<CreateOrderRequest, OrderData>($"users/{quidaxUserId}/orders", request, ct);
        }

        public Task<OrderData> GetOrderAsync(string quidaxUserId, string orderId, CancellationToken ct = default)
        {
            return GetAsync<OrderData>($"users/{quidaxUserId}/orders/{orderId}", ct);
        }

        /// <summary>Cancels an order: POST /users/{user_id}/orders/{order_id}/cancel. Cancellation is queued at Quidax and confirmed by the order.cancelled webhook.</summary>
        public Task<OrderData> CancelOrderAsync(string quidaxUserId, string orderId, CancellationToken ct = default)
        {
            return PostAsync<object?, OrderData>($"users/{quidaxUserId}/orders/{orderId}/cancel", null, ct);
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


