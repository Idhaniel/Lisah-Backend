using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record StandardPaymentRequest(
    [property: JsonPropertyName("tx_ref")] string TxRef,
    [property: JsonPropertyName("amount")] decimal Amount,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("redirect_url")] string RedirectUrl,
    [property: JsonPropertyName("customer")] StandardCustomer Customer,
    [property: JsonPropertyName("payment_options")] string PaymentOptions = "card",
    [property: JsonPropertyName("meta")] Dictionary<string, string>? Meta = null);
}
