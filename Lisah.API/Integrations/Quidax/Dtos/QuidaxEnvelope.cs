using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    // Since Quidax wraps everything in { status, message, data }. Numeric values come as STRINGS.
    public sealed record QuidaxEnvelope<T>(
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] T? Data);
}
