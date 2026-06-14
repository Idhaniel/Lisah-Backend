using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    public sealed record SwapQuotationData(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("from_currency")] string FromCurrency,
    [property: JsonPropertyName("to_currency")] string ToCurrency,
    [property: JsonPropertyName("quoted_price")] string? QuotedPrice,
    [property: JsonPropertyName("quoted_currency")] string? QuotedCurrency,
    [property: JsonPropertyName("from_amount")] string FromAmount,
    [property: JsonPropertyName("to_amount")] string ToAmount,
    [property: JsonPropertyName("confirmed")] bool Confirmed,
    [property: JsonPropertyName("expires_at")] string? ExpiresAt,
    [property: JsonPropertyName("created_at")] string? CreatedAt);
}
