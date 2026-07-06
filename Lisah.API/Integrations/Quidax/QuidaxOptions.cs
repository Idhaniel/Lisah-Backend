namespace Lisah.API.Integrations.Quidax
{
    public sealed class QuidaxOptions
    {
        public const string SectionName = "Quidax";

        /// <summary>
        /// Quidax API 3.0 base URL. Per the current docs (docs.quidax.io, "API 3.0" OpenAPI specs)
        /// v3 is served from https://openapi.quidax.io/exchange-open-api/api/v1/ while the legacy
        /// v1 host is https://app.quidax.io/api/v1/. The endpoint PATHS are identical between the
        /// two, so this value is the only thing that changes. Test vs live is decided by the KEY.
        /// </summary>
        public string BaseUrl { get; init; } = "https://openapi.quidax.io/exchange-open-api/api/v1/";

        /// <summary>Secret key (full access). Server-side only — never sent to a client.</summary>
        public string ApiKey { get; init; } = string.Empty;

        /// <summary>The secret you set when configuring your webhook in the Quidax dashboard. Used to authenticate webhooks.</summary>
        public string WebhookSecret { get; init; } = string.Empty;

        /// <summary>The fiat your users trade with. Quidax currency codes are lowercase (e.g. "ngn").</summary>
        public string FiatCurrency { get; init; } = "ngn";

        /// <summary>Longest lock a user may request, in days. Guards against fat-finger multi-decade locks.</summary>
        public int MaxLockDays { get; init; } = 1825; // 5 years

        /// <summary>Shortest lock a user may request, in days.</summary>
        public int MinLockDays { get; init; } = 1;

        /// <summary>
        /// The only coins tradeable directly against fiat ("gateway" coins). Fiat is the expensive,
        /// treasury-heavy leg, so it's funneled through one liquid pair: NGN ⇄ USDT by default.
        /// Everything else is reached via crypto→crypto converts (usdt→btc, btc→eth, ...), which
        /// live entirely inside the user's sub-account — no float, no PSA moves, no ledger.
        /// </summary>
        public string[] FiatGatewayCoins { get; init; } = new[] { "usdt" };
    }
}
