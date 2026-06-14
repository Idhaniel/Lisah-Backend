using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record StandardPaymentData(
    [property: JsonPropertyName("link")] string Link);
}
