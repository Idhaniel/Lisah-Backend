namespace Lisah.API.Entities
{
    public class WebhookEventEntity
    {
        public int Id { get; set; }
        public string WebhookId { get; set; }   
        public string Type { get; set; }        
        public string Status { get; set; }      
        public DateTime ProcessedAt { get; set; } = DateTime.UtcNow;
    }
}
