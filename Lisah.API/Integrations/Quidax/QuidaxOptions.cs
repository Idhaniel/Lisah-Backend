namespace Lisah.API.Integrations.Quidax
{
    public sealed class QuidaxOptions
    {
        public const string SectionName = "Quidax";

        /// <summary>Always https://app.quidax.io/api/v1 — test vs live is decided by the KEY, not the URL.</summary>
        public string BaseUrl { get; init; } = "https://app.quidax.io/api/v1/";

        /// <summary>Secret key (full access). Server-side only — never sent to a client.</summary>
        public string ApiKey { get; init; } = string.Empty;

        /// <summary>The secret you set when configuring your webhook in the Quidax dashboard. Used to authenticate webhooks.</summary>
        public string WebhookSecret { get; init; } = string.Empty;

        /// <summary>The fiat your users trade with. Quidax currency codes are lowercase (e.g. "ngn").</summary>
        public string FiatCurrency { get; init; } = "ngn";
    }
}
