using Lisah.API.Dtos.Flutterwave;
using Lisah.API.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Text;
using System.Text.Json;

namespace Lisah.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [ApiExplorerSettings(IgnoreApi = true)]
    public class WebhooksController : ControllerBase
    {
        private readonly IFlutterwaveWebhookService _webhookService;
        private readonly ILogger<WebhooksController> _logger;

        public WebhooksController(
            IFlutterwaveWebhookService webhookService,
            ILogger<WebhooksController> logger)
        {
            _webhookService = webhookService;
            _logger = logger;
        }

        [HttpPost("flutterwave")]
        public async Task<IActionResult> Flutterwave()
        {
            // Read raw body before anything else — needed for signature verification
            Request.EnableBuffering();
            using var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true);
            var rawBody = await reader.ReadToEndAsync();
            Request.Body.Position = 0;

            var signature = Request.Headers["flutterwave-signature"].FirstOrDefault();
            if (string.IsNullOrEmpty(signature))
            {
                _logger.LogWarning("Webhook received with no flutterwave-signature header.");
                return Unauthorized();
            }

            if (!_webhookService.IsValidSignature(rawBody, signature))
            {
                _logger.LogWarning("Webhook signature mismatch — request discarded.");
                return Unauthorized();
            }

            FlutterwaveWebhookDto payload;
            try
            {
                payload = JsonSerializer.Deserialize<FlutterwaveWebhookDto>(rawBody);
                if (payload is null) throw new JsonException("Null payload.");
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Failed to deserialize Flutterwave webhook body.");
                return BadRequest();
            }

            // Return 200 immediately as required — Flutterwave times out after 60s
            // For long-running work you'd enqueue a background job here instead
            _ = Task.Run(async () =>
            {
                try
                {
                    await _webhookService.ProcessAsync(payload);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing webhook {WebhookId}", payload.WebhookId);
                }
            });

            return Ok();
        }
    }
}
