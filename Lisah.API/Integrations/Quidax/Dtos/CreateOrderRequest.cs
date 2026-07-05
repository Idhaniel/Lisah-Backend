using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    /// <summary>
    /// Body of POST /users/{user_id}/orders.
    ///  - ord_type: "limit" or "market" (Quidax defaults to limit when omitted).
    ///  - price: required for limit, MUST be omitted for market — hence WhenWritingNull.
    ///  - volume: always required, in BASE units (the coin amount).
    /// All numbers are sent as invariant-culture strings, matching how Quidax parses them.
    /// </summary>
    public sealed record CreateOrderRequest(
        [property: JsonPropertyName("market")] string Market,

        [property: JsonPropertyName("side")] string Side,

        [property: JsonPropertyName("ord_type")] string OrdType,

        [property: JsonPropertyName("volume")] string Volume,

        [property: JsonPropertyName("price")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? Price = null);
}
