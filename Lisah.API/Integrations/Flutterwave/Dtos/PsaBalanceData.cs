using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record PsaBalanceData(
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("available_balance")] decimal AvailableBalance,
    [property: JsonPropertyName("ledger_balance")] decimal? LedgerBalance);
}
