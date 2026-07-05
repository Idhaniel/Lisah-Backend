using Lisah.API.Data;
using Lisah.API.Dtos;
using Lisah.API.Entities;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace Lisah.API.Services
{
    /// <summary>
    /// All money movement goes through here. Every method is safe to call twice with the same
    /// ProviderReference: the second call is a no-op (DuplicateIgnored). The balance and the
    /// posting are written in one transaction, so they can never disagree.
    /// </summary>
    public sealed class WalletLedgerService(LisahDbContext db, ILogger<WalletLedgerService> logger)
    {
        /// <summary>Credit a wallet (deposit confirmed, or a hold reversal). Idempotent per (provider, providerReference).</summary>
        public Task<LedgerPostResult> CreditAsync(int walletId, decimal amount, string currency, LedgerType type, string providerReference, string reference, string? relatedReference = null, string? narration = null, string provider = "flutterwave", CancellationToken ct = default)
            => PostAsync(LedgerDirection.Credit, type, walletId, amount, currency, providerReference, reference, relatedReference, narration, LedgerOutcome.Settled, provider, ct);

        /// <summary>Reserve/debit a wallet (a hold). Idempotent per (provider, providerReference) and balance-guarded.</summary>
        public Task<LedgerPostResult> TryDebitAsync(int walletId, decimal amount, string currency, LedgerType type, string providerReference, string reference, string? narration = null, string provider = "flutterwave", CancellationToken ct = default)
            => PostAsync(LedgerDirection.Debit, type, walletId, amount, currency, providerReference, reference, null, narration, LedgerOutcome.Pending, provider, ct);

        private async Task<LedgerPostResult> PostAsync(LedgerDirection direction, LedgerType type, int walletId, decimal amount, string currency, string providerReference, string reference, string? relatedReference, string? narration, LedgerOutcome outcome, string provider, CancellationToken ct)
        {
            if (amount <= 0m) throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be positive.");
            if (string.IsNullOrWhiteSpace(providerReference)) throw new ArgumentException("ProviderReference required.");

            amount = decimal.Round(amount, 2, MidpointRounding.ToEven);

            // Fast path: already posted (the common case for webhook retries). No transaction needed.
            if (await ExistsAsync(provider, providerReference, ct))
                return new(LedgerPostStatus.DuplicateIgnored, null);

            // A retrying execution strategy (EnableRetryOnFailure) needs the whole transaction expressed
            // as one retryable unit, so we run it inside the strategy.
            var strategy = db.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);

                // 1) Move the cached balance with a single atomic UPDATE. This also row-locks the wallet,
                //    serializing all postings for THIS wallet (keeping the hash chain ordered) while leaving
                //    other wallets fully concurrent.
                int affected;
                if (direction == LedgerDirection.Credit)
                {
                    affected = await db.Set<WalletEntity>()
                        .Where(w => w.Id == walletId)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(w => w.Balance, w => w.Balance + amount)
                            .SetProperty(w => w.UpdatedAt, _ => DateTime.UtcNow), ct);

                    if (affected == 0)
                        throw new InvalidOperationException($"Wallet {walletId} not found.");
                }
                else // Debit: only succeeds if the funds are actually there (WHERE Balance >= amount).
                {
                    affected = await db.Set<WalletEntity>()
                        .Where(w => w.Id == walletId && w.Balance >= amount)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(w => w.Balance, w => w.Balance - amount)
                            .SetProperty(w => w.UpdatedAt, _ => DateTime.UtcNow), ct);

                    if (affected == 0)
                    {
                        // 0 rows => insufficient funds, missing wallet, or a duplicate that beat the fast path.
                        await tx.RollbackAsync(ct);
                        if (await ExistsAsync(provider, providerReference, ct))
                            return new LedgerPostResult(LedgerPostStatus.DuplicateIgnored, null);
                        if (!await db.Set<WalletEntity>().AnyAsync(w => w.Id == walletId, ct))
                            throw new InvalidOperationException($"Wallet {walletId} not found.");
                        return new LedgerPostResult(LedgerPostStatus.InsufficientFunds, null);
                    }
                }

                // 2) Link into the chain. Reading the tail is safe: we hold the wallet row lock from step 1.
                var tail = await db.Set<LedgerEntryEntity>()
                    .Where(e => e.WalletId == walletId)
                    .OrderByDescending(e => e.Sequence)
                    .Select(e => new { e.Sequence, e.EntryHash })
                    .FirstOrDefaultAsync(ct);

                var sequence = (tail?.Sequence ?? 0) + 1;
                var previousHash = tail?.EntryHash ?? "GENESIS";

                var entry = new LedgerEntryEntity
                {
                    WalletId = walletId,
                    Sequence = sequence,
                    Direction = direction,
                    Type = type,
                    Amount = amount,
                    Currency = currency,
                    Reference = reference,
                    ProviderReference = providerReference,
                    Provider = provider,
                    RelatedReference = relatedReference,
                    Narration = narration,
                    Outcome = outcome,
                    SettledAt = outcome == LedgerOutcome.Settled ? DateTime.UtcNow : null,
                    PreviousHash = previousHash
                };
                entry.EntryHash = ComputeHash(entry, previousHash);

                db.Set<LedgerEntryEntity>().Add(entry);

                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    // Lost a race on the unique (Provider, ProviderReference) or (WalletId, Sequence) index.
                    // Roll back — which also reverts the balance UPDATE from step 1 — and treat as duplicate.
                    await tx.RollbackAsync(ct);
                    db.Entry(entry).State = EntityState.Detached; // don't re-send this insert later
                    if (await ExistsAsync(provider, providerReference, ct))
                        return new LedgerPostResult(LedgerPostStatus.DuplicateIgnored, null);
                    throw; // a genuinely different failure
                }

                await tx.CommitAsync(ct);
                return new LedgerPostResult(LedgerPostStatus.Applied, entry);
            });
        }

        /// <summary>
        /// Flip a pending debit hold to Settled. Matches by Reference + Direction=Debit (NOT by
        /// Type) so it works for every hold flavour: WithdrawalHold, CryptoBuyHold,
        /// CryptoOrderBuyHold. (Previously this filtered on Type == WithdrawalHold, which silently
        /// no-op'd for crypto buy holds — they stayed Pending forever.) Atomic + idempotent.
        /// </summary>
        public Task MarkWithdrawalSettledAsync(string reference, CancellationToken ct = default) =>
            db.Set<LedgerEntryEntity>()
              .Where(e => e.Reference == reference
                       && e.Direction == LedgerDirection.Debit
                       && e.Outcome == LedgerOutcome.Pending)
              .ExecuteUpdateAsync(s => s
                  .SetProperty(e => e.Outcome, LedgerOutcome.Settled)
                  .SetProperty(e => e.SettledAt, _ => DateTime.UtcNow), ct);

        /// <summary>
        /// Reverse a failed hold: post a compensating credit (idempotent) and flip the hold to
        /// Reversed (only if still Pending — a settled hold is never unwound). Matches any debit
        /// hold by Reference, so it works for withdrawals AND crypto buy holds. Idempotent end to end.
        /// </summary>
        public async Task<LedgerPostResult> ReverseWithdrawalAsync(string reference, CancellationToken ct = default)
        {
            var hold = await db.Set<LedgerEntryEntity>().AsNoTracking()
                .FirstOrDefaultAsync(e => e.Reference == reference && e.Direction == LedgerDirection.Debit, ct);
            if (hold is null) return new(LedgerPostStatus.DuplicateIgnored, null);
            if (hold.Outcome == LedgerOutcome.Settled) return new(LedgerPostStatus.DuplicateIgnored, null);

            var result = await CreditAsync(
                hold.WalletId, hold.Amount, hold.Currency, LedgerType.WithdrawalReversal,
                providerReference: $"REV-{hold.ProviderReference}",
                reference: $"REV-{hold.Reference}",
                relatedReference: hold.Reference,
                narration: "Hold reversal",
                provider: hold.Provider, ct: ct);

            await db.Set<LedgerEntryEntity>()
                .Where(e => e.Reference == reference
                         && e.Direction == LedgerDirection.Debit
                         && e.Outcome == LedgerOutcome.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(e => e.Outcome, LedgerOutcome.Reversed)
                    .SetProperty(e => e.SettledAt, _ => DateTime.UtcNow), ct);

            return result;
        }

        /// <summary>
        /// Partially refund a hold: the hold settled for less than was reserved (e.g. a market buy
        /// filled at a better price, or a limit buy was cancelled after a partial fill). Posts a
        /// credit for the unspent difference, linked to the hold. Idempotent by providerReference.
        /// </summary>
        public async Task<LedgerPostResult> RefundHoldDifferenceAsync(string holdReference, decimal refundAmount, string narration, CancellationToken ct = default)
        {
            if (refundAmount <= 0m) return new(LedgerPostStatus.DuplicateIgnored, null);

            var hold = await db.Set<LedgerEntryEntity>().AsNoTracking()
                .FirstOrDefaultAsync(e => e.Reference == holdReference && e.Direction == LedgerDirection.Debit, ct);
            if (hold is null) return new(LedgerPostStatus.DuplicateIgnored, null);

            return await CreditAsync(
                hold.WalletId, decimal.Round(refundAmount, 2, MidpointRounding.ToEven), hold.Currency,
                LedgerType.CryptoOrderRefund,
                providerReference: $"RFD-{hold.ProviderReference}",
                reference: $"RFD-{hold.Reference}",
                relatedReference: hold.Reference,
                narration: narration,
                provider: hold.Provider, ct: ct);
        }

        /// <summary>
        /// Integrity audit: recompute the chain and confirm balance == signed sum of postings.
        /// Run this in a reconciliation job; if it ever returns false, freeze the wallet and investigate.
        /// </summary>
        public async Task<bool> VerifyIntegrityAsync(int walletId, CancellationToken ct = default)
        {
            var entries = await db.Set<LedgerEntryEntity>()
                .Where(e => e.WalletId == walletId)
                .OrderBy(e => e.Sequence)
                .ToListAsync(ct);

            var previousHash = "GENESIS";
            long expectedSequence = 1;
            decimal sum = 0m;

            foreach (var e in entries)
            {
                if (e.Sequence != expectedSequence) return false;              // gap or reorder
                if (e.PreviousHash != previousHash) return false;              // broken link
                if (e.EntryHash != ComputeHash(e, previousHash)) return false; // edited fields
                sum += e.SignedAmount;
                previousHash = e.EntryHash;
                expectedSequence++;
            }

            var balance = await db.Set<WalletEntity>()
                .Where(w => w.Id == walletId).Select(w => (decimal?)w.Balance).FirstOrDefaultAsync(ct);
            return balance.HasValue && balance.Value == sum;
        }

        private Task<bool> ExistsAsync(string provider, string providerReference, CancellationToken ct) =>
            db.Set<LedgerEntryEntity>()
              .AnyAsync(e => e.Provider == provider && e.ProviderReference == providerReference, ct);

        private static string ComputeHash(LedgerEntryEntity e, string previousHash)
        {
            // Canonical, culture-invariant representation of the IMMUTABLE fields only (Outcome excluded).
            var canonical = string.Join('|',
                e.WalletId,
                e.Sequence,
                (int)e.Direction,
                (int)e.Type,
                e.Amount.ToString("F2", CultureInfo.InvariantCulture),
                e.Currency,
                e.Provider,
                e.ProviderReference,
                e.Reference,
                e.RelatedReference ?? "",
                previousHash);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        }
    }
}
