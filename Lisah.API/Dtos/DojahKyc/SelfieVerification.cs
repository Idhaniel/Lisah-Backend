using System.Text.Json.Serialization;

namespace Lisah.API.Dtos.DojahKyc
{
    public class SelfieVerification
    {
        [JsonPropertyName("confidence_value")] 
        public double ConfidenceValue { get; set; }

        [JsonPropertyName("match")]
        public bool Match { get; set; }
    }
}
