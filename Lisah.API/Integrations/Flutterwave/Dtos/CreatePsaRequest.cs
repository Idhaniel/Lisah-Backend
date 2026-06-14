using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record CreatePsaRequest(
        [property: JsonPropertyName("account_name")] string AccountName,

        [property: JsonPropertyName("email")] string Email,

        [property: JsonPropertyName("country")] string Country = "NG",

        [property: JsonPropertyName("bank_code")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? BankCode = null);
}
