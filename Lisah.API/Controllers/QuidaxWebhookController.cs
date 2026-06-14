using Lisah.API.Data;
using Lisah.API.Entities;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Lisah.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [AllowAnonymous]
    public class QuidaxWebhookController : ControllerBase
    {
        private readonly LisahDbContext _dbContext;
        private readonly WalletLedgerService _ledger;
        private readonly QuidaxOptions _quidaxOptions;
        private readonly ILogger<CryptoController> _logger;

        public QuidaxWebhookController(LisahDbContext dbContext, WalletLedgerService ledger, IOptions<QuidaxOptions> quidaxOptions, ILogger<CryptoController> logger)
        {
            _dbContext = dbContext;
            _ledger = ledger;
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

            // We only act on swap lifecycle events; everything else is acknowledged and ignored.
            var isCompleted = evt.Contains("swap", StringComparison.OrdinalIgnoreCase) &&
                              (evt.Contains("completed", StringComparison.OrdinalIgnoreCase) || evt.Contains("success", StringComparison.OrdinalIgnoreCase));

            var isFailed = evt.Contains("swap", StringComparison.OrdinalIgnoreCase) &&
                           (evt.Contains("failed", StringComparison.OrdinalIgnoreCase) || evt.Contains("reversed", StringComparison.OrdinalIgnoreCase));

            if (!isCompleted && !isFailed)
            {
                return Ok();
            }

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
            if (trade.Status is CryptoTradeStatus.Completed or CryptoTradeStatus.Failed)
            {
                return Ok(); // already final, idempotent
            }

            try
            {
                if (isCompleted)
                {
                    await CompleteAsync(trade, ct);
                }
                else
                {
                    await FailAsync(trade, ct);
                }
            }
            catch (Exception ex)
            {
                // Transient DB/ledger error — return 500 so Quidax retries the (idempotent) path.
                _logger.LogError(ex, "Error processing Quidax swap {SwapId}; returning 500 for retry.", swapId);
                return StatusCode(StatusCodes.Status500InternalServerError);
            }

            return Ok();
        }

        private async Task CompleteAsync(CryptoTradeEntity trade, CancellationToken ct)
        {
            if (trade.Side == CryptoTradeSide.Buy)
            {
                // The NGN was reserved at confirm; finalize that spend. The crypto now lives in the Quidax wallet.
                await _ledger.MarkWithdrawalSettledAsync(trade.Reference, ct);
            }
            else // Sell: credit the NGN proceeds into the user's ledger.
            {
                var ngnWallet = await _dbContext.Wallets.FirstOrDefaultAsync(w => w.UserId == trade.UserId && w.Currency == "NGN", ct);
                if (ngnWallet is not null)
                {
                    await _ledger.CreditAsync(
                        ngnWallet.Id, trade.FiatAmount, "NGN", LedgerType.CryptoSellCredit,
                        providerReference: trade.SwapId!, reference: $"{trade.Reference}-CREDIT",
                        narration: $"Sell {trade.FromCurrency.ToUpperInvariant()}", ct: ct);
                }
                else
                {
                    _logger.LogError("Sell completed but user {UserId} has no NGN wallet to credit (trade {Ref}).", trade.UserId, trade.Reference);
                }
            }

            trade.Status = CryptoTradeStatus.Completed;
            trade.CompletedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync(ct);
        }

        private async Task FailAsync(CryptoTradeEntity trade, CancellationToken ct)
        {
            // Buy failed: refund the reserved NGN. Sell failed: nothing was debited in our ledger, so nothing to undo.
            if (trade.Side == CryptoTradeSide.Buy)
            {
                await _ledger.ReverseWithdrawalAsync(trade.Reference, ct);
            }

            trade.Status = CryptoTradeStatus.Failed;
            await _dbContext.SaveChangesAsync(ct);
        }

        // ---- signature ----
        // Header format: quidax-signature: t=<unix>,s=<hex>. Signed payload is `${t}.${rawBody}` with HMAC-SHA256.
        private bool IsValidSignature(string rawBody)
        {
            var secret = _quidaxOptions.WebhookSecret;
            if (string.IsNullOrEmpty(secret))
            {
                return false;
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
