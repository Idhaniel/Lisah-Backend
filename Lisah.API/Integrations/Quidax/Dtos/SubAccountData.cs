using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    public sealed record SubAccountData(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("sn")] string? Sn,
    [property: JsonPropertyName("email")] string? Email,
    [property: JsonPropertyName("first_name")] string? FirstName,
    [property: JsonPropertyName("last_name")] string? LastName,
    [property: JsonPropertyName("display_name")] string? DisplayName,
    [property: JsonPropertyName("created_at")] string? CreatedAt);
}
