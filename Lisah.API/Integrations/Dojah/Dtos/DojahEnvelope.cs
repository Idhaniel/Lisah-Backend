using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Dojah.Dtos
{
    public class DojahEnvelope<T> 
    { 
        [JsonPropertyName("entity")] 
        public T Entity { get; set; } 
    }
}
