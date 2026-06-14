using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record StaticAccountData(
    [property: JsonPropertyName("static_account")] string StaticAccount,
    [property: JsonPropertyName("bank_name")] string BankName,
    [property: JsonPropertyName("bank_code")] string BankCode,
    [property: JsonPropertyName("currency")] string Currency);
}
