using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    // Instandt swap btw
    // Provide exactly ONE of from_amount / to_amount.
    public sealed record CreateSwapRequest(
        [property: JsonPropertyName("from_currency")] string FromCurrency,

        [property: JsonPropertyName("to_currency")] string ToCurrency,

        [property: JsonPropertyName("from_amount")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? FromAmount = null,

        [property: JsonPropertyName("to_amount")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? ToAmount = null);
}
