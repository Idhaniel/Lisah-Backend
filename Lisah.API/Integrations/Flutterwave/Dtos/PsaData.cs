using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record PsaData(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("account_reference")] string AccountReference,
    [property: JsonPropertyName("account_name")] string AccountName,
    [property: JsonPropertyName("barter_id")] string BarterId,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("country")] string Country,
    [property: JsonPropertyName("nuban")] string? Nuban,
    [property: JsonPropertyName("bank_name")] string? BankName,
    [property: JsonPropertyName("bank_code")] string? BankCode,
    [property: JsonPropertyName("status")] string Status);
}
