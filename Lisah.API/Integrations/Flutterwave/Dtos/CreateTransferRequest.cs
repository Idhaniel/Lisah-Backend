using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record CreateTransferRequest(
    [property: JsonPropertyName("account_bank")] string AccountBank,
    [property: JsonPropertyName("account_number")] string AccountNumber,
    [property: JsonPropertyName("amount")] decimal Amount,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("reference")] string Reference,
    [property: JsonPropertyName("narration")] string? Narration,
    [property: JsonPropertyName("debit_subaccount")] string? DebitSubaccount = null,
    [property: JsonPropertyName("debit_currency")] string? DebitCurrency = null,
    [property: JsonPropertyName("callback_url")] string? CallbackUrl = null,
    // International/USD corridors require beneficiary details here (beneficiary_name, routing_number,
    // swift_code, beneficiary_address, etc.). The exact keys vary by destination — see the
    // "International (USD, EUR, & GBP)" doc and pass a matching object.
    [property: JsonPropertyName("meta")] object? Meta = null);
}
