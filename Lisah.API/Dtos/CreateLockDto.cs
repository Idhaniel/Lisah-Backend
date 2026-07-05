using Lisah.API;

namespace Lisah.API.Dtos
{
    /// <summary>
    /// Manually lock a quantity of an asset the user already holds.
    /// AssetType defaults to Crypto; symbol is e.g. "btc" (crypto) or "AAPL" (stocks, later).
    /// </summary>
    public sealed record CreateLockDto(
        string Symbol,
        decimal Quantity,
        int LockDays,
        AssetType AssetType = AssetType.Crypto,
        string? Note = null);
}
