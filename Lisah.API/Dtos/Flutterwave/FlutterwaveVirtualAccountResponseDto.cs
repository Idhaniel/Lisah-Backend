using System.Text.Json.Serialization;

namespace Lisah.API.Dtos.Flutterwave
{
    public class FlutterwaveVirtualAccountResponseDto
    {
        [JsonPropertyName("status")]
        public string Status { get; set; }

        [JsonPropertyName("message")]
        public string Message { get; set; }

        [JsonPropertyName("data")]
        public FlutterwaveVirtualAccountDataDto Data { get; set; }

        // present on failure
        [JsonPropertyName("error")]
        public FlutterwaveErrorDto? Error { get; set; }
    }
}
