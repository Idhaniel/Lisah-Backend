using Lisah.API.Data;
using Lisah.API.Dtos.Flutterwave;
using Lisah.API.Entities;
using Lisah.API.Interfaces;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace Lisah.API.Services
{
    public class FlutterwaveWebhookService : IFlutterwaveWebhookService
    {
        private readonly LisahDbContext _db;
        private readonly IConfiguration _config;
        private readonly ILogger<FlutterwaveWebhookService> _logger;

        public FlutterwaveWebhookService(
            LisahDbContext db,
            IConfiguration config,
            ILogger<FlutterwaveWebhookService> logger
            )
        {
            _db = db;
            _config = config;
            _logger = logger;
        }

        public bool IsValidSignature(string rawBody, string signature)
        {
            var secretHash = _config["Flutterwave:SecretHash"];
            if (string.IsNullOrEmpty(secretHash))
                throw new InvalidOperationException("Flutterwave secret hash is not configured.");

            var key = Encoding.UTF8.GetBytes(secretHash);
            using var hmac = new HMACSHA256(key);
            var computed = Convert.ToBase64String(
                hmac.ComputeHash(Encoding.UTF8.GetBytes(rawBody))
            );

            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(computed),
                Encoding.UTF8.GetBytes(signature)
            );
        }

        public async Task ProcessAsync(FlutterwaveWebhookDto payload)
        {
            // Idempotency check — same webhook delivered twice is a no-no
            var alreadyProcessed = await _db.WebhookEvents
                .AnyAsync(x => x.WebhookId == payload.WebhookId
                            && x.Status == payload.Data.Status);

            if (alreadyProcessed)
            {
                _logger.LogInformation(
                    "Duplicate webhook received and skipped. WebhookId: {WebhookId}",
                    payload.WebhookId
                );
                return;
            }
            // Record it before processing so a crash mid-way doesn't re-process on retry
            _db.WebhookEvents.Add(new WebhookEventEntity
            {
                WebhookId = payload.WebhookId,
                Type = payload.Type,
                Status = payload.Data.Status
            });
            await _db.SaveChangesAsync();

            if (payload.Type == "charge.completed" && payload.Data.Status == "succeeded")
            {
                await HandleChargeCompletedAsync(payload.Data);
            }
            else
            {
                _logger.LogInformation(
                    "Unhandled webhook type or status. Type: {Type}, Status: {Status}",
                    payload.Type, payload.Data.Status
                );
            }
        }

        private async Task HandleChargeCompletedAsync(FlutterwaveWebhookDataDto data)
        {
            // Match payment to a user via the reference on their virtual account
            var virtualAccount = await _db.VirtualAccounts
                .FirstOrDefaultAsync(x => x.Reference == data.Reference);

            if (virtualAccount is null)
            {
                _logger.LogWarning(
                    "Received charge.completed for unknown reference: {Reference}",
                    data.Reference
                );
                return;
            }

            var wallet = await _db.Wallets
                .FirstOrDefaultAsync(x => x.UserId == virtualAccount.UserId);
            if (wallet is null)
            {
                _logger.LogError(
                    "Wallet not found for userId {UserId} despite having a virtual account.",
                    virtualAccount.UserId
                );
                return;
            }

            wallet.Balance += data.Amount;
            await _db.SaveChangesAsync();

            _logger.LogInformation(
                "Credited {Amount} {Currency} to userId {UserId} wallet. ChargeId: {ChargeId}",
                data.Amount, data.Currency, virtualAccount.UserId, data.ChargeId
            );
        }
    }
}
