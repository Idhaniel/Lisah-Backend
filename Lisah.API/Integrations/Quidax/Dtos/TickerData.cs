using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    public sealed record TickerData(
    [property: JsonPropertyName("buy")] decimal Buy,
    [property: JsonPropertyName("sell")] decimal Sell,
    [property: JsonPropertyName("low")] decimal Low,
    [property: JsonPropertyName("high")] decimal High,
    [property: JsonPropertyName("open")] decimal Open,
    [property: JsonPropertyName("last")] decimal Last,
    [property: JsonPropertyName("vol")] decimal Vol);
}
