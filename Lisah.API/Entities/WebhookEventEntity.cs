namespace Lisah.API.Entities
{
    public class WebhookEventEntity
    {
        public int Id { get; set; }
        public string WebhookId { get; set; }   // Flutterwave's "id" field e.g. wbk_xxx
        public string Type { get; set; }        // e.g. "charge.completed"
        public string Status { get; set; }      // the data.status at time of processing
        public DateTime ProcessedAt { get; set; } = DateTime.UtcNow;
    }
}
