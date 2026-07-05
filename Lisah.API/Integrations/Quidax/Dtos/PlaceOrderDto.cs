namespace Lisah.API.Integrations.Quidax.Dtos
{
    /// <summary>
    /// Body of POST /api/crypto/orders.
    ///
    /// LIMIT:  { coin, side, orderType: "limit",  price (NGN per coin), volume (coin amount), lockDays? }
    /// MARKET buy:  { coin, side: "buy",  orderType: "market", spendAmount (NGN to spend), lockDays? }
    /// MARKET sell: { coin, side: "sell", orderType: "market", volume (coin amount) }
    ///
    /// For a market buy the user thinks in naira, not coin volume, so they give SpendAmount and we
    /// derive the volume from the live ticker. lockDays only applies to buys.
    /// </summary>
    public sealed record PlaceOrderDto(
        string Coin,
        string Side,
        string OrderType,
        decimal? Price = null,
        decimal? Volume = null,
        decimal? SpendAmount = null,
        int? LockDays = null);
}
