using System.Text.Json.Serialization;

namespace Lisah.API.Dtos.DojahKyc
{
    public class DojahEnvelope<T> 
    { 
        [JsonPropertyName("entity")] 
        public T Entity { get; set; } 
    }
}
