using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    public sealed record WalletData(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("currency")] string Currency,     // lowercase "ngn", "btc"
    [property: JsonPropertyName("balance")] string Balance,       // string decimal
    [property: JsonPropertyName("locked")] string? Locked,
    [property: JsonPropertyName("staked")] string? Staked,
    [property: JsonPropertyName("converted_balance")] string? ConvertedBalance,
    [property: JsonPropertyName("reference_currency")] string? ReferenceCurrency,
    [property: JsonPropertyName("is_crypto")] bool IsCrypto,
    [property: JsonPropertyName("deposit_address")] string? DepositAddress,
    [property: JsonPropertyName("destination_tag")] string? DestinationTag);
}
