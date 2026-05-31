using Lisah.API.Data;
using Lisah.API.Dtos.DojahKyc;
using Lisah.API.Dtos.Flutterwave;
using Lisah.API.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Lisah.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [ApiExplorerSettings(IgnoreApi = true)]
    public class WebhooksController : ControllerBase
    {
        private readonly LisahDbContext _db;
        private readonly IFlutterwaveWebhookService _webhookService;
        private readonly IConfiguration _config;
        private readonly ILogger<WebhooksController> _logger;

        public WebhooksController(
            IFlutterwaveWebhookService webhookService,
            ILogger<WebhooksController> logger,
            IConfiguration config,
            LisahDbContext db)
        {
            _webhookService = webhookService;
            _logger = logger;
            _config = config;
            _db = db;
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

        [HttpPost("dojah")]
        public async Task<IActionResult> HandleKyc()
        {
            // 1) Read the raw body (we need it as-received to verify the signature)
            Request.EnableBuffering();
            using var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true);
            var raw = await reader.ReadToEndAsync();
            Request.Body.Position = 0;

            // 2) Verify signature
            var sig = Request.Headers["x-dojah-signature"].FirstOrDefault();
            var secret = _config["Dojah:SecretKey"];
            if (string.IsNullOrEmpty(sig) || string.IsNullOrEmpty(secret) || !VerifySignature(raw, secret, sig))
            {
                _logger.LogWarning("Dojah webhook signature invalid or missing");
                return Unauthorized();
            }

            // 3) Parse (no `entity` wrapper for webhooks)
            VerificationDetailsEntity? payload;
            try
            {
                payload = JsonSerializer.Deserialize<VerificationDetailsEntity>(raw,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception ex) { _logger.LogError(ex, "Bad webhook JSON"); return BadRequest(); }

            if (payload is null) return BadRequest();

            // 4) Only act on completed verifications. Ack the rest with 200 so Dojah doesn't retry.
            if (!string.Equals(payload.VerificationStatus, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation("Webhook ref {Ref} status={Status} — no action", payload.ReferenceId, payload.VerificationStatus);
                return Ok();
            }

            // 5) Resolve the user via metadata.user_id (set by the widget)
            string? userIdStr = null;
            if (payload.Metadata?.TryGetProperty("user_id", out var v) == true) userIdStr = v.GetString();
            if (!int.TryParse(userIdStr, out var userId))
            {
                _logger.LogWarning("Webhook ref {Ref} missing/invalid user_id metadata", payload.ReferenceId);
                return Ok();  // ack — nothing actionable but not Dojah's fault
            }

            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
            if (user is null) { _logger.LogWarning("Webhook user {Uid} not found", userId); return Ok(); }

            // 6) Idempotent — if /confirm already ran first, we're done
            if (user.IsKycVerified) return Ok();

            // 7) Defensive per-step checks (same as ConfirmKyc)
            if (payload.Data?.Selfie?.Status != true || payload.Data?.GovernmentData?.Status != true)
            {
                _logger.LogWarning("Webhook ref {Ref} Completed but per-step status not all true", payload.ReferenceId);
                return Ok();
            }

            var bvn = payload.Data?.GovernmentData?.Data?.Bvn?.Entity;
            var userData = payload.Data?.UserData?.Data;
            user.FirstName = bvn?.FirstName ?? userData?.FirstName ?? "";
            user.LastName = bvn?.LastName ?? userData?.LastName ?? "";
            user.BVN = bvn?.Bvn;
            user.IsKycVerified = true;
            await _db.SaveChangesAsync();

            _logger.LogInformation("KYC verified via webhook for user {Uid} (ref {Ref})", userId, payload.ReferenceId);
            return Ok();
        }
        private static bool VerifySignature(string body, string secret, string providedSig)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var computed = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(computed),
                Encoding.UTF8.GetBytes(providedSig.ToLowerInvariant()));
        }
    }
}