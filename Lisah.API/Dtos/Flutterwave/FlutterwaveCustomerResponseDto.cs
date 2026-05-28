using System.Text.Json.Serialization;

namespace Lisah.API.Dtos.Flutterwave
{
    public class FlutterwaveCustomerResponseDto
    {
        [JsonPropertyName("status")]
        public string Status { get; set; }

        [JsonPropertyName("message")]
        public string Message { get; set; }

        [JsonPropertyName("data")]
        public FlutterwaveCustomerDataDto Data { get; set; }
    }
}
