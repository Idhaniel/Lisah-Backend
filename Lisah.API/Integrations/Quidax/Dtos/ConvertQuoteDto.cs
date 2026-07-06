namespace Lisah.API.Integrations.Quidax.Dtos
{
    /// <summary>
    /// Crypto → crypto instant swap (e.g. usdt → btc). Amount is in the FROM coin. Runs entirely
    /// inside the user's sub-account: no fiat, no ledger, no float. lockDays auto-locks the
    /// RECEIVED coin on completion — this is the "buy (with USDT) and lock" path.
    /// </summary>
    public sealed record ConvertQuoteDto(string FromCoin, string ToCoin, decimal Amount, int? LockDays = null);
}
