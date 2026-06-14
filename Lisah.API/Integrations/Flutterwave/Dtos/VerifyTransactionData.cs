using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record VerifyTransactionData(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("tx_ref")] string TxRef,
    [property: JsonPropertyName("amount")] decimal Amount,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("customer")] VerifyCustomer? Customer);
}
