using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Dojah.Dtos
{
    public class LivenessEntity 
    { 
        [JsonPropertyName("liveness")] 
        public LivenessResult Liveness { get; set; } 

        [JsonPropertyName("face")] 
        public FaceInfo Face { get; set; } 

    }
    public class FaceInfo
    {
        [JsonPropertyName("detected")] 
        public bool Detected { get; set; }

        [JsonPropertyName("message")] 
        public string Message { get; set; }

        [JsonPropertyName("quality")] 
        public FaceQuality Quality { get; set; }
    }
    public class FaceQuality
    {
        [JsonPropertyName("brightness")] 
        public double Brightness { get; set; }

        [JsonPropertyName("sharpness")] 
        public double Sharpness { get; set; }
    }
    public class LivenessResult
    {
        [JsonPropertyName("spoof")] 
        public bool Spoof { get; set; }

        [JsonPropertyName("confidence")] 
        public double Confidence { get; set; }
    }
}
