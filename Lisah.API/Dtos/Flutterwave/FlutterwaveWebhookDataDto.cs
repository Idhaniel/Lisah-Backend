using System.Text.Json.Serialization;

namespace Lisah.API.Dtos.Flutterwave
{
    public class FlutterwaveWebhookDataDto
    {
        [JsonPropertyName("id")]
        public string ChargeId { get; set; }

        [JsonPropertyName("amount")]
        public decimal Amount { get; set; }

        [JsonPropertyName("currency")]
        public string Currency { get; set; }

        [JsonPropertyName("status")]
        public string Status { get; set; }

        [JsonPropertyName("reference")]
        public string Reference { get; set; }  // matches VirtualAccountEntity.Reference
    }
}
