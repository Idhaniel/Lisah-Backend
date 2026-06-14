using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record FundPsaViaTransferRequest(
    [property: JsonPropertyName("account_bank")] string AccountBank,
    [property: JsonPropertyName("account_number")] string AccountNumber,
    [property: JsonPropertyName("amount")] decimal Amount,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("reference")] string Reference,
    [property: JsonPropertyName("narration")] string? Narration = "Wallet funding");
}
