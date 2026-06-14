using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record VerifyCustomer(
    [property: JsonPropertyName("email")] string? Email);
}
