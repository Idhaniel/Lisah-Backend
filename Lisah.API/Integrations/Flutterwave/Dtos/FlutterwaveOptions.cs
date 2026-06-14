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
    }
}
