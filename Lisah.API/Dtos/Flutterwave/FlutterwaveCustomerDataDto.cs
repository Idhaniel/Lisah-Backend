using System.Text.Json.Serialization;

namespace Lisah.API.Dtos.Flutterwave
{
    public class FlutterwaveCustomerDataDto
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("email")]
        public string Email { get; set; }
    }
}
