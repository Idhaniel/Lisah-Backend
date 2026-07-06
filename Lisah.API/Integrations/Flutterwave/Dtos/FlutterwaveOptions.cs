namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed class FlutterwaveOptions
    {
        public const string SectionName = "Flutterwave";

        /// <summary>Always https://api.flutterwave.com — same host for test & live; the KEY decides the mode.</summary>
        public string BaseUrl { get; init; } = "https://api.flutterwave.com";

        /// <summary>FLWSECK_TEST-... or FLWSECK-... . Server-side only. Never sent to a client.</summary>
        public string SecretKey { get; init; } = string.Empty;

        /// <summary>Public key (FLWPUBK...). Only needed if you build inline/client checkout. Safe to expose.</summary>
        public string PublicKey { get; init; } = string.Empty;

        /// <summary>The exact secret hash you set in Dashboard → Settings → Webhooks. Used to authenticate webhooks.</summary>
        public string WebhookSecretHash { get; init; } = string.Empty;

        /// <summary>Where Flutterwave redirects the user after a hosted (Standard) card checkout.</summary>
        public string CardRedirectUrl { get; init; } = string.Empty;

        /// <summary>
        /// Your MERCHANT wallet's Flutterwave wallet number (found in Dashboard → Settings, sometimes
        /// called the merchant/barter id of the main balance). Used as the destination of internal
        /// PSA→merchant transfers (account_bank "flutterwave") when a user spends NGN on crypto.
        /// Confirm with Flutterwave support that wallet-to-wallet transfers out of PSAs are enabled
        /// on your account before going live.
        /// </summary>
        public string MerchantWalletNumber { get; init; } = string.Empty;

        /// <summary>
        /// TEST MODE ONLY: FLW test-mode transfers stay PENDING forever unless the reference ends
        /// with "_PMCK" (their documented mock-success marker). With this on, every transfer
        /// reference gets the suffix appended so transfer.completed webhooks actually fire and the
        /// whole settle/reverse pipeline is testable end-to-end. NEVER enable in live mode.
        /// </summary>
        public bool AppendTestMockSuffix { get; init; } = false;
    }
}
