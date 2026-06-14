using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public class FlutterwaveWebhookDto
    {
        [JsonPropertyName("id")]
        public string WebhookId { get; set; }

        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("timestamp")]
        public long Timestamp { get; set; }

        [JsonPropertyName("data")]
        public FlutterwaveWebhookDataDto Data { get; set; }
    }
}
