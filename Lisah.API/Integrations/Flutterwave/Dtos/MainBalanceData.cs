using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    /// <summary>GET /v3/balances/{currency} — the merchant (main) wallet balance.</summary>
    public sealed record MainBalanceData(
        [property: JsonPropertyName("currency")] string Currency,
        [property: JsonPropertyName("available_balance")] decimal AvailableBalance,
        [property: JsonPropertyName("ledger_balance")] decimal LedgerBalance);
}
