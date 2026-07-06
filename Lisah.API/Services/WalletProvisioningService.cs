using Lisah.API.Data;
using Lisah.API.Entities;
using Lisah.API.Integrations.Flutterwave;
using Lisah.API.Integrations.Flutterwave.Dtos;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Integrations.Quidax.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Lisah.API.Services
{
    /// <summary>
    /// Auto-provisions everything a freshly-KYC'd user needs — the NGN wallet (FLW PSA with a
    /// static account number) and the Quidax sub-account — so there's no "create wallet" step in
    /// the product: pass KYC, see your account number, start funding.
    ///
    /// Called BEST-EFFORT from the KYC success paths: a provider hiccup must never fail a KYC that
    /// Dojah already approved. Every step is claim-first + idempotent (same pattern as the manual
    /// endpoints), so it's safe to call repeatedly — the manual POST /api/wallets endpoint remains
    /// as the retry path, and trading endpoints still lazily ensure the Quidax sub-account.
    /// </summary>
    public sealed class WalletProvisioningService
    {
        private readonly LisahDbContext _db;
        private readonly FlutterwaveService _flutterwave;
        private readonly QuidaxService _quidax;
        private readonly ILogger<WalletProvisioningService> _logger;

        public WalletProvisioningService(LisahDbContext db, FlutterwaveService flutterwave, QuidaxService quidax, ILogger<WalletProvisioningService> logger)
        {
            _db = db;
            _flutterwave = flutterwave;
            _quidax = quidax;
            _logger = logger;
        }

        /// <summary>Provision NGN wallet + Quidax sub-account. Never throws — failures are logged and retried later (manual endpoint / lazy ensure).</summary>
        public async Task ProvisionAfterKycAsync(UserEntity user, CancellationToken ct = default)
        {
            try
            {
                await EnsureNgnWalletAsync(user, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Post-KYC NGN wallet provisioning failed for user {UserId}; POST /api/wallets remains as the retry.", user.Id);
            }

            try
            {
                await EnsureQuidaxSubAccountAsync(user, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Post-KYC Quidax sub-account provisioning failed for user {UserId}; trading endpoints will lazily retry.", user.Id);
            }
        }

        private async Task EnsureNgnWalletAsync(UserEntity user, CancellationToken ct)
        {
            if (await _db.Wallets.AnyAsync(w => w.UserId == user.Id && w.Currency == "NGN", ct))
            {
                return;
            }

            // Claim the (UserId, Currency) slot FIRST — the unique index guards against races with
            // the manual endpoint or a concurrent KYC path.
            var wallet = new WalletEntity
            {
                UserId = user.Id,
                Currency = "NGN",
                Provider = WalletProvider.FlutterwavePsa
            };
            _db.Add(wallet);
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                _db.Entry(wallet).State = EntityState.Detached;
                return; // someone else claimed it — done
            }

            try
            {
                var psa = await _flutterwave.CreateWalletAsync(new CreatePsaRequest($"{user.LastName} {user.FirstName}", user.Email), ct);

                StaticAccountData? account = null;
                try
                {
                    account = await _flutterwave.GetStaticAccountAsync(psa.AccountReference, ct);
                }
                catch (FlutterwaveException ex)
                {
                    _logger.LogWarning(ex, "Static account not ready for {Ref} during auto-provision.", psa.AccountReference);
                }

                wallet.AccountReference = psa.AccountReference;
                wallet.BarterId = psa.BarterId;
                wallet.Nuban = account?.StaticAccount ?? psa.Nuban;
                wallet.BankName = account?.BankName ?? psa.BankName;
                wallet.BankCode = account?.BankCode ?? psa.BankCode;
                wallet.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);

                _logger.LogInformation("Auto-provisioned NGN wallet for user {UserId} ({Nuban}).", user.Id, wallet.Nuban);
            }
            catch (FlutterwaveException)
            {
                // Release the claim so the manual endpoint can retry cleanly.
                _db.Remove(wallet);
                await _db.SaveChangesAsync(ct);
                throw;
            }
        }

        private async Task EnsureQuidaxSubAccountAsync(UserEntity user, CancellationToken ct)
        {
            if (await _db.QuidaxAccounts.AnyAsync(a => a.UserId == user.Id, ct))
            {
                return;
            }

            var sub = await _quidax.CreateSubAccountAsync(new CreateSubAccountRequest(user.Email, user.FirstName ?? "Lisah", user.LastName ?? "User"), ct);
            var account = new QuidaxAccountEntity { UserId = user.Id, QuidaxUserId = sub.Id, Sn = sub.Sn };
            _db.Add(account);
            try
            {
                await _db.SaveChangesAsync(ct);
                _logger.LogInformation("Auto-provisioned Quidax sub-account for user {UserId}.", user.Id);
            }
            catch (DbUpdateException)
            {
                _db.Entry(account).State = EntityState.Detached; // raced — the other row wins; this sub-account is orphaned at Quidax (harmless)
            }
        }
    }
}
