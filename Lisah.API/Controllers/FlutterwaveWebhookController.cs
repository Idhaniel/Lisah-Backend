using Lisah.API.Data;
using Lisah.API.Entities;
using Lisah.API.Integrations.Flutterwave;
using Lisah.API.Integrations.Flutterwave.Dtos;
using Lisah.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Lisah.API.Controllers
{
    [Route("api/webhooks/flutterwave")]
    [ApiController]
    [ApiExplorerSettings(IgnoreApi = true)]
    [AllowAnonymous]
    public class FlutterwaveWebhookController : ControllerBase
    {
        private readonly IWebHostEnvironment _env;
        private readonly LisahDbContext _dbContext;
        private readonly FlutterwaveService _flutterwaveService;
        private readonly WalletLedgerService _ledger;
        private readonly FlutterwaveOptions _flw;
        private readonly ILogger<FlutterwaveWebhookController> _logger;

        public FlutterwaveWebhookController(
            LisahDbContext dbContext,
            FlutterwaveService flutterwave,
            WalletLedgerService ledger,
            IOptions<FlutterwaveOptions> flwOptions,
            IWebHostEnvironment env,
            ILogger<FlutterwaveWebhookController> logger)
        {
            _dbContext = dbContext;
            _flutterwaveService = flutterwave;
            _ledger = ledger;
            _flw = flwOptions.Value;
            _logger = logger;
            _env = env;
        }

        [HttpPost]
        public async Task<IActionResult> Receive(CancellationToken ct)
        {
            // Read the raw body ONCE. Don't also take a [FromBody] param — the stream can only be read once.
            string raw;
            using (var reader = new StreamReader(Request.Body))
            {
                raw = await reader.ReadToEndAsync(ct);
            }

            _logger.LogInformation("FLW webhook raw: {Raw}", raw);

            // 1) Authenticate the source (v3 sends your configured secret hash in verif-hash).
            if (!Request.Headers.TryGetValue("verif-hash", out var signature) || !IsValidSignature(signature!))
            {
                _logger.LogWarning("Rejected Flutterwave webhook: bad or missing verif-hash.");
                return Unauthorized();
            }

            JsonElement payload;
            try
            {
                payload = JsonDocument.Parse(raw).RootElement;
            }
            catch (JsonException)
            {
                _logger.LogWarning("Flutterwave webhook body was not valid JSON.");
                return Ok(); // nothing actionable; don't make them retry a malformed body
            }

            var evt = payload.TryGetProperty("event", out var e) ? e.GetString() : null;
            var data = payload.TryGetProperty("data", out var d) ? d : default;
            // Legacy/flat card webhook: no "event"/"data", fields sit at the root, type is in "event.type".
            if (evt is null && payload.TryGetProperty("event.type", out var legacyType))
            {
                var t = legacyType.GetString();
                // CARD_TRANSACTION / ACCOUNT_TRANSACTION are charge events in the flat format.
                if (t is "CARD_TRANSACTION" or "ACCOUNT_TRANSACTION")
                {
                    evt = "charge.completed";
                    data = payload;          // the root IS the charge data in this format
                }
            }

            if (evt is null || data.ValueKind != JsonValueKind.Object)
            {
                _logger.LogWarning("Webhook missing event/data. event={Evt} dataKind={Kind}", evt, data.ValueKind);
                return Ok();
            }

            // 2) Process. Every handler is idempotent (the ledger's unique index is the real guard), so
            //    re-delivery is safe. We DON'T pre-mark anything as "seen" — that could strand a deposit if
            //    processing failed after the mark. Instead: succeed → 200; transient failure → throw → 500
            //    so Flutterwave retries and we run the same idempotent path again.
            try
            {
                switch (evt)
                {
                    case "charge.completed":
                        await HandleChargeAsync(data, ct);
                        break;
                    case "transfer.completed":
                        await HandleTransferAsync(data, ct);
                        break;
                }
            }
            catch (FlutterwaveException ex) when (IsTransient(ex.StatusCode))
            {
                _logger.LogError(ex, "Transient error processing {Event}; 500 for retry.", evt);
                return StatusCode(StatusCodes.Status500InternalServerError);
            }
            catch (FlutterwaveException ex)
            {
                // Permanent (400/401/403/422): retrying won't help. Log loudly, ack the webhook, fix out-of-band.
                _logger.LogError(ex, "Permanent error processing {Event}; acking to stop retries.", evt);
                return Ok();
            }

            return Ok();
        }

        // IsTransient: 5xx, 408, 429
        static bool IsTransient(HttpStatusCode s)
        {
            return (int)s >= 500 || s == HttpStatusCode.RequestTimeout || s == HttpStatusCode.TooManyRequests;
        }

        // A card charge completed → verify, settle into the wallet exactly once.
        private async Task HandleChargeAsync(JsonElement data, CancellationToken ct)
        {
            var status = GetString(data, "status");
            var txRef = GetString(data, "tx_ref") ?? GetString(data, "txRef");
            var flwId = data.TryGetProperty("id", out var idEl) && idEl.TryGetInt64(out var id) ? id : 0;
            if (txRef is null || flwId == 0 || !TryParseWalletId(txRef, out var walletId)) return;
            if (!string.Equals(status, "successful", StringComparison.OrdinalIgnoreCase)) return;

            // Authoritative check — never credit from the webhook body alone.
            var verified = await _flutterwaveService.VerifyTransactionAsync(flwId, ct);
            if (!string.Equals(verified.Status, "successful", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(verified.TxRef, txRef, StringComparison.Ordinal))
            {
                return;
            }

            var wallet = await _dbContext.Set<WalletEntity>().FirstOrDefaultAsync(w => w.Id == walletId, ct);
            if (wallet is null)
            { 
                _logger.LogWarning("Charge {TxRef} for unknown wallet {WalletId}", txRef, walletId);
                return; 
            }
            if (!string.Equals(verified.Currency, wallet.Currency, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Currency mismatch on {TxRef}: charge {C} vs wallet {W}", txRef, verified.Currency, wallet.Currency);
                return;
            }

            var amount = verified.Amount; // credit exactly what Flutterwave confirms was paid

            // For an NGN PSA wallet, sweep the collected funds from your main balance into the customer's
            // PSA so the money is physically where withdrawals debit from. Idempotent by reference; a
            // duplicate means a prior delivery already swept it.
            if (wallet.Provider == WalletProvider.FlutterwavePsa && wallet.BarterId is not null)
            {
                try
                {
                    await _flutterwaveService.FundWalletViaTransferAsync(new FundPsaViaTransferRequest(
                        AccountBank: "flutterwave", AccountNumber: wallet.BarterId,
                        Amount: amount, Currency: wallet.Currency, Reference: $"FUND-{txRef}"), ct);
                }
                catch (FlutterwaveException ex) when (IsDuplicateReference(ex))
                {
                    _logger.LogInformation("PSA sweep for {TxRef} already done (duplicate reference).", txRef);
                }
            }

            // Post the credit. Idempotent by (flutterwave, flwId): re-delivery is a no-op.
            await _ledger.CreditAsync(
                wallet.Id, amount, wallet.Currency, LedgerType.Deposit,
                providerReference: flwId.ToString(), reference: txRef, narration: "Card deposit", ct: ct);
        }

        // transfer.completed covers (a) our outgoing withdrawals and (b) inbound NGN bank-transfer funding.
        private async Task HandleTransferAsync(JsonElement data, CancellationToken ct)
        {
            var status = GetString(data, "status");           // SUCCESSFUL / FAILED
            var reference = GetString(data, "reference");
            var debitCurrency = GetString(data, "debit_currency");
            if (reference is null)
            {
                return;
            }

            // (a) An outgoing withdrawal we initiated (reference starts with "WD-").
            if (reference.StartsWith("WD-", StringComparison.Ordinal))
            {
                if (string.Equals(status, "SUCCESSFUL", StringComparison.OrdinalIgnoreCase))
                {
                    await _ledger.MarkWithdrawalSettledAsync(reference, ct);
                }
                else if (string.Equals(status, "FAILED", StringComparison.OrdinalIgnoreCase))
                {
                    await _ledger.ReverseWithdrawalAsync(reference, ct); // returns funds, idempotently
                }

                return;
            }

            // (b) Inbound funding straight into a PSA via its static account (debit_currency == "PSA").
            if (string.Equals(debitCurrency, "PSA", StringComparison.OrdinalIgnoreCase)
                && string.Equals(status, "SUCCESSFUL", StringComparison.OrdinalIgnoreCase))
            {
                var accountNumber = GetString(data, "account_number"); // the wallet's NUBAN
                var amount = GetDecimal(data, "amount");
                if (accountNumber is null || amount <= 0)
                {
                    return;
                }

                var wallet = await _dbContext.Set<WalletEntity>().FirstOrDefaultAsync(w => w.Nuban == accountNumber, ct);
                if (wallet is null)
                {
                    return; // not one of our customer wallets
                }

                await _ledger.CreditAsync(
                    wallet.Id, amount, "NGN", LedgerType.Deposit,
                    providerReference: reference, reference: reference, narration: "Bank transfer funding", ct: ct);
            }
        }

        [HttpGet("/payment/return")]
        public ContentResult PaymentReturn()
        {
            return Content(System.IO.File.ReadAllText(Path.Combine(_env.WebRootPath, "payment-return.html")), "text/html");
        }

        private bool IsValidSignature(string provided)
        {
            var expected = _flw.WebhookSecretHash;
            if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(provided)) return false;
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(expected));
        }

        private static bool IsDuplicateReference(FlutterwaveException ex)
        {
            return (ex.RawBody?.Contains("duplicate", StringComparison.OrdinalIgnoreCase) ?? false)
            || ex.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryParseWalletId(string reference, out int walletId)
        {
            walletId = 0;
            var parts = reference.Split('-');
            return parts.Length >= 2 && int.TryParse(parts[1], out walletId);
        }

        private static string? GetString(JsonElement el, string prop)
        {
            return el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()
            : el.TryGetProperty(prop, out var n) && n.ValueKind == JsonValueKind.Number ? n.ToString()
            : null;
        }

        private static decimal GetDecimal(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out var v)) return 0m;
            return v.ValueKind switch
            {
                JsonValueKind.Number => v.GetDecimal(),
                JsonValueKind.String when decimal.TryParse(v.GetString(), out var d) => d,
                _ => 0m
            };
        }

    }
}
