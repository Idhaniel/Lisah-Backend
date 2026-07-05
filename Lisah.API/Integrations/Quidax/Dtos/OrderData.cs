using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    /// <summary>A { unit, amount } pair as Quidax returns money/volume figures. Amount is a string decimal.</summary>
    public sealed record MoneyAmount(
        [property: JsonPropertyName("unit")] string? Unit,
        [property: JsonPropertyName("amount")] string? Amount);

    public sealed record OrderMarketInfo(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("base_unit")] string? BaseUnit,
        [property: JsonPropertyName("quote_unit")] string? QuoteUnit);

    public sealed record OrderTradeData(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("price")] MoneyAmount? Price,
        [property: JsonPropertyName("volume")] MoneyAmount? Volume,
        [property: JsonPropertyName("total")] MoneyAmount? Total,
        [property: JsonPropertyName("created_at")] string? CreatedAt);

    /// <summary>
    /// Response of POST/GET /users/{user_id}/orders[...]. Statuses: "wait" (on the book),
    /// "done" (fully matched), "cancel" (cancelled). Numbers arrive as strings.
    /// Note: trades_count is intentionally omitted — Quidax returns it as a number in some
    /// payloads and a string in others, which breaks strict typing.
    /// </summary>
    public sealed record OrderData(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("reference")] string? Reference,
        [property: JsonPropertyName("market")] OrderMarketInfo? Market,
        [property: JsonPropertyName("side")] string? Side,
        [property: JsonPropertyName("order_type")] string? OrderType,
        [property: JsonPropertyName("price")] MoneyAmount? Price,
        [property: JsonPropertyName("avg_price")] MoneyAmount? AvgPrice,
        [property: JsonPropertyName("volume")] MoneyAmount? Volume,
        [property: JsonPropertyName("origin_volume")] MoneyAmount? OriginVolume,
        [property: JsonPropertyName("executed_volume")] MoneyAmount? ExecutedVolume,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("created_at")] string? CreatedAt,
        [property: JsonPropertyName("updated_at")] string? UpdatedAt,
        [property: JsonPropertyName("done_at")] string? DoneAt,
        [property: JsonPropertyName("trades")] IReadOnlyList<OrderTradeData>? Trades);
}
