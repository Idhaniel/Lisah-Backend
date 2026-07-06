using Lisah.API.Data;
using Lisah.API.Entities;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Lisah.API.Controllers
{
    /// <summary>
    /// Receives Quidax webhooks for swap and order lifecycle events. Two layers of trust:
    ///  1. Signature check (quidax-signature: t=&lt;unix&gt;,s=&lt;hex HMAC-SHA256 of "t.body"&gt;) when a
    ///     webhook secret is configured.
    ///  2. Re-query: before ANY money moves, the swap/order is re-fetched from the Quidax API and
    ///     the authoritative state/amounts are used — exactly what the docs recommend ("verify
    ///     events by re-querying"). A forged webhook therefore can't move money; at worst it makes
    ///     us do a lookup.
    /// All money paths are idempotent (ledger unique index + unique lock idempotency key), so
    /// re-delivery is always safe.
    /// </summary>
    [ApiExplorerSettings(IgnoreApi = true)]
    [Route("api/[controller]")]
    [ApiController]
    [AllowAnonymous]
    public class QuidaxWebhookController : ControllerBase
    {
        private readonly LisahDbContext _dbContext;
        private readonly TradeSettlementService _settlement;
        private readonly QuidaxOptions _quidaxOptions;
        private readonly ILogger<QuidaxWebhookController> _logger;

        public QuidaxWebhookController(
            LisahDbContext dbContext,
            TradeSettlementService settlement,
            IOptions<QuidaxOptions> quidaxOptions,
            ILogger<QuidaxWebhookController> logger)
        {
            _dbContext = dbContext;
            _settlement = settlement;
            _quidaxOptions = quidaxOptions.Value;
            _logger = logger;
        }

        [HttpPost]
        public async Task<IActionResult> Receive(CancellationToken ct)
        {
            // Read the raw body ONCE — the signature is an HMAC over the exact bytes, so we must not re-serialize.
            string raw;
            using (var reader = new StreamReader(Request.Body))
            {
                raw = await reader.ReadToEndAsync(ct);
            }

            if (!IsValidSignature(raw))
            {
                _logger.LogWarning("Rejected Quidax webhook: bad or missing signature.");
                return Unauthorized();
            }

            JsonElement root;
            try
            {
                root = JsonDocument.Parse(raw).RootElement;
            }
            catch (JsonException)
            {
                _logger.LogWarning("Quidax webhook body was not valid JSON.");
                return Ok();
            }

            var evt = GetString(root, "event");
            if (evt is null || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                return Ok();
            }

            try
            {
                // Swap lifecycle: swap_transaction.completed / .failed / .reversed
                if (evt.Contains("swap", StringComparison.OrdinalIgnoreCase))
                {
                    var isCompleted = evt.Contains("completed", StringComparison.OrdinalIgnoreCase) || evt.Contains("success", StringComparison.OrdinalIgnoreCase);
                    var isFailed = evt.Contains("failed", StringComparison.OrdinalIgnoreCase) || evt.Contains("reversed", StringComparison.OrdinalIgnoreCase);
                    if (isCompleted || isFailed)
                    {
                        return await HandleSwapAsync(data, isCompleted, ct);
                    }
                }

                // Order lifecycle: order.done / order.cancelled
                if (evt.Contains("order", StringComparison.OrdinalIgnoreCase))
                {
                    var isDone = evt.Contains("done", StringComparison.OrdinalIgnoreCase);
                    var isCancelled = evt.Contains("cancel", StringComparison.OrdinalIgnoreCase);
                    if (isDone || isCancelled)
                    {
                        return await HandleOrderAsync(data, ct);
                    }
                }

                // Internal-transfer failures: our settlement moves (DLV-/SWP-/RTN- references) should
                // never be rejected between our own accounts — if one is, a human needs to look.
                if (evt.Contains("withdraw", StringComparison.OrdinalIgnoreCase) &&
                    evt.Contains("reject", StringComparison.OrdinalIgnoreCase))
                {
                    var reference = GetString(data, "reference");
                    if (reference is not null &&
                        (reference.StartsWith("DLV-") || reference.StartsWith("SWP-") || reference.StartsWith("RTN-")))
                    {
                        _logger.LogCritical("Quidax REJECTED internal settlement transfer {Reference} — funds may be sitting in the wrong account. Investigate immediately.", reference);
                    }
                    return Ok();
                }
            }
            catch (QuidaxException ex)
            {
                // The re-query failed — return 500 so Quidax retries and we verify then.
                _logger.LogError(ex, "Re-query failed while processing {Event}; 500 for retry.", evt);
                return StatusCode(StatusCodes.Status500InternalServerError);
            }
            catch (Exception ex)
            {
                // Transient DB/ledger error — return 500 so Quidax retries the (idempotent) path.
                _logger.LogError(ex, "Error processing Quidax event {Event}; returning 500 for retry.", evt);
                return StatusCode(StatusCodes.Status500InternalServerError);
            }

            return Ok(); // everything else is acknowledged and ignored
        }

        // ---------------- swaps ----------------

        private async Task<IActionResult> HandleSwapAsync(JsonElement data, bool webhookSaysCompleted, CancellationToken ct)
        {
            var swapId = GetString(data, "id");
            if (swapId is null)
            {
                return Ok();
            }

            var trade = await _dbContext.CryptoTrades.FirstOrDefaultAsync(t => t.SwapId == swapId, ct);
            if (trade is null)
            {
                _logger.LogInformation("Quidax swap {SwapId} has no matching trade.", swapId);
                return Ok();
            }

            // The settlement service re-queries Quidax for the authoritative state before any money
            // moves — a forged webhook can at most make us do a lookup.
            var final = await _settlement.TrySettleSwapAsync(trade, ct);
            if (!final)
            {
                // Webhook and API disagree (e.g. still "processing"). Ask for a retry rather than guessing.
                _logger.LogWarning("Swap {SwapId} webhook said {State} but API says it's still in flight; retrying later.",
                    swapId, webhookSaysCompleted ? "completed" : "failed");
                return StatusCode(StatusCodes.Status500InternalServerError);
            }

            return Ok();
        }

        // ---------------- orders ----------------

        private async Task<IActionResult> HandleOrderAsync(JsonElement data, CancellationToken ct)
        {
            var orderId = GetString(data, "id");
            if (orderId is null)
            {
                return Ok();
            }

            var order = await _dbContext.CryptoOrders.FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
            if (order is null)
            {
                _logger.LogInformation("Quidax order {OrderId} has no matching row.", orderId);
                return Ok();
            }

            var final = await _settlement.TrySettleOrderAsync(order, ct);
            if (!final)
            {
                _logger.LogWarning("Order {OrderId} webhook fired but API still says it's open; retrying later.", orderId);
                return StatusCode(StatusCodes.Status500InternalServerError);
            }

            return Ok();
        }

        // ---- signature ----
        // Header format: quidax-signature: t=<unix>,s=<hex>. Signed payload is `${t}.${rawBody}` with HMAC-SHA256.
        private bool IsValidSignature(string rawBody)
        {
            var secret = _quidaxOptions.WebhookSecret;
            if (string.IsNullOrEmpty(secret))
            {
                // No secret configured. We don't hard-fail because every money-moving path re-queries
                // the Quidax API before acting — but configure the secret; it's free defense in depth.
                _logger.LogWarning("Quidax webhook accepted WITHOUT signature check (no WebhookSecret configured). Re-query verification still applies.");
                return true;
            }

            if (!Request.Headers.TryGetValue("quidax-signature", out var header) || header.Count == 0)
            {
                return false;
            }

            string[] parts = header.ToString().Split(',');
            if (parts.Length < 2)
            {
                return false;
            }

            string? timestamp = null, signature = null;
            foreach (var part in parts)
            {
                var kv = part.Split('=', 2);
                if (kv.Length != 2)
                {
                    continue;
                }

                var key = kv[0].Trim();
                if (key == "t")
                {
                    timestamp = kv[1].Trim();
                }
                else if (key == "s")
                {
                    signature = kv[1].Trim();
                }
            }
            if (timestamp is null || signature is null)
            {
                return false;
            }

            var payload = $"{timestamp}.{rawBody}";
            var computed = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload)));

            // Constant-time compare; both sides upper-cased so casing can't cause a false mismatch.
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(computed),
                Encoding.UTF8.GetBytes(signature.ToUpperInvariant()));
        }

        private static string? GetString(JsonElement obj, string name)
        {
            return obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

    }
}
