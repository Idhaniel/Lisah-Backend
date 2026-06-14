using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    public sealed record CreateSubAccountRequest(
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("first_name")] string FirstName,
    [property: JsonPropertyName("last_name")] string LastName);
}
