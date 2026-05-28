using System.Text.Json.Serialization;

namespace Lisah.API.Dtos.Flutterwave
{
    public class FlutterwaveErrorDto
    {
        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("code")]
        public string Code { get; set; }

        [JsonPropertyName("message")]
        public string Message { get; set; }
    }
}
