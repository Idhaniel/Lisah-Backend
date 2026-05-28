using System.Text.Json.Serialization;

namespace Lisah.API.Dtos.DojahKyc
{
    public class BvnVerifyEntity
    {
        [JsonPropertyName("first_name")] public string FirstName { get; set; }
        [JsonPropertyName("last_name")] public string LastName { get; set; }
        [JsonPropertyName("middle_name")] public string MiddleName { get; set; }
        [JsonPropertyName("phone_number1")] public string PhoneNumber1 { get; set; }
        [JsonPropertyName("selfie_verification")] public SelfieVerification SelfieVerification { get; set; }
    }
}
