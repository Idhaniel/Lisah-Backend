using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    public sealed record SwapTransactionData(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("from_currency")] string FromCurrency,
    [property: JsonPropertyName("to_currency")] string ToCurrency,
    [property: JsonPropertyName("from_amount")] string? FromAmount,
    [property: JsonPropertyName("received_amount")] string? ReceivedAmount,
    [property: JsonPropertyName("execution_price")] string? ExecutionPrice,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("swap_quotation")] SwapQuotationData? SwapQuotation);
}
