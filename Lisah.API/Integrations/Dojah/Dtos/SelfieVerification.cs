using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Dojah.Dtos
{
    public class SelfieVerification
    {
        [JsonPropertyName("confidence_value")] 
        public double ConfidenceValue { get; set; }

        [JsonPropertyName("match")]
        public bool Match { get; set; }
    }
}
