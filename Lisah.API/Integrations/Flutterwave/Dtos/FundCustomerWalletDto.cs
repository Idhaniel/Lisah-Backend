using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public class FundCustomerWalletDto
    {
        [JsonPropertyName("beneficiary")]
        public string Beneficiary { get; set; }

        [JsonPropertyName("currency")]
        public string Currency { get; set; } = "NGN";

        [JsonPropertyName("amount")]
        public int Amount { get; set; }
    }
}
