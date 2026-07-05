namespace Lisah.API.Integrations.Quidax.Dtos
{
    /// <summary>
    /// Buy: Amount is NGN to spend. Sell: Amount is coin quantity to sell.
    /// LockDays (buys only): if set, the purchased crypto is auto-locked for that many days
    /// the moment the swap completes.
    /// </summary>
    public sealed record TradeQuoteDto(string Coin, decimal Amount, int? LockDays = null);
}
