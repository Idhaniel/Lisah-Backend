using Lisah.API.Entities;
using Lisah.API.Integrations.Flutterwave;
using Lisah.API.Integrations.Flutterwave.Dtos;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Integrations.Quidax.Dtos;
using Microsoft.Extensions.Options;
using System.Globalization;

namespace Lisah.API.Services
{
    /// <summary>
    /// All PHYSICAL money movement between provider accounts lives here. The model, per product
    /// decision: users never hold NGN at Quidax.
    ///
    ///   BUY  : user PSA --(FLW internal)--> merchant wallet ; swap executes on the Quidax MASTER
    ///          (whose NGN float pays) ; bought crypto --(Quidax internal)--> user sub-account.
    ///   SELL : crypto is already in the sub, so the swap executes on the SUB ; the NGN proceeds
    ///          are swept --(Quidax internal)--> master within seconds of the fill ; the user's
    ///          ledger is credited and their PSA topped up from the merchant wallet so bank
    ///          withdrawals keep working.
    ///
    /// Net effect: the Quidax master NGN float shrinks on buys and grows on sells; the FLW merchant
    /// wallet does the opposite. A human/treasury job rebalances the two occasionally (bank transfer
    /// FLW → Quidax NGN deposit, or a Quidax NGN withdrawal → your bank). Money can't teleport
    /// between providers — a float is the only way, but it's a float YOU hold, never the user.
    ///
    /// Every method is retry-safe: FLW dedupes transfer references, Quidax rejects duplicate
    /// withdrawal references, and both cases are treated as "already done".
    /// </summary>
    public sealed class TreasuryService
    {
        private readonly FlutterwaveService _flutterwave;
        private readonly QuidaxService _quidax;
        private readonly FlutterwaveOptions _flwOptions;
        private readonly QuidaxOptions _quidaxOptions;
        private readonly TreasuryOptions _treasuryOptions;
        private readonly ILogger<TreasuryService> _logger;

        // Auto-rebalance cooldown is process-wide: a burst of buys must not fire a burst of bank transfers.
        private static DateTime _lastAutoRebalanceUtc = DateTime.MinValue;
        private static readonly object _rebalanceGate = new();

        public TreasuryService(FlutterwaveService flutterwave, QuidaxService quidax,
            IOptions<FlutterwaveOptions> flwOptions, IOptions<QuidaxOptions> quidaxOptions,
            IOptions<TreasuryOptions> treasuryOptions,
            ILogger<TreasuryService> logger)
        {
            _flutterwave = flutterwave;
            _quidax = quidax;
            _flwOptions = flwOptions.Value;
            _quidaxOptions = quidaxOptions.Value;
            _treasuryOptions = treasuryOptions.Value;
            _logger = logger;
        }

        // ---------------- Flutterwave leg (NGN) ----------------

        /// <summary>
        /// Pull the NGN a user is spending on crypto out of their PSA into the merchant wallet
        /// (internal FLW wallet-to-wallet transfer, account_bank "flutterwave"). Reference-idempotent.
        /// </summary>
        public async Task MoveUserNgnToMerchantAsync(WalletEntity ngnWallet, decimal amount, string reference, CancellationToken ct = default)
        {
            if (ngnWallet.Provider != WalletProvider.FlutterwavePsa || ngnWallet.AccountReference is null)
            {
                // Self-managed wallet: nothing physical to move — the ledger hold is the whole story.
                _logger.LogInformation("Treasury: wallet {WalletId} is not a PSA; skipping physical PSA→merchant move for {Ref}.", ngnWallet.Id, reference);
                return;
            }
            if (string.IsNullOrEmpty(_flwOptions.MerchantWalletNumber))
            {
                _logger.LogWarning("Treasury: Flutterwave:MerchantWalletNumber not configured — PSA→merchant move for {Ref} SKIPPED. Ledger is correct but physical PSA balance will drift.", reference);
                return;
            }

            try
            {
                await _flutterwave.CreateTransferAsync(new CreateTransferRequest(
                    AccountBank: "flutterwave",
                    AccountNumber: _flwOptions.MerchantWalletNumber,
                    Amount: amount,
                    Currency: "NGN",
                    Reference: reference,
                    Narration: "Crypto purchase",
                    DebitSubaccount: ngnWallet.AccountReference,
                    DebitCurrency: "NGN"), ct);
            }
            catch (FlutterwaveException ex) when (IsDuplicate(ex.RawBody, ex.Message))
            {
                _logger.LogInformation("Treasury: PSA→merchant {Ref} already executed (duplicate reference).", reference);
            }
        }

        /// <summary>
        /// Return/deliver NGN to a user's PSA from the merchant wallet: sell proceeds, buy-failure
        /// returns, and order refunds. Same internal transfer your card-deposit sweep already uses.
        /// </summary>
        public async Task MoveMerchantNgnToUserAsync(WalletEntity ngnWallet, decimal amount, string reference, string narration, CancellationToken ct = default)
        {
            if (ngnWallet.Provider != WalletProvider.FlutterwavePsa || ngnWallet.BarterId is null)
            {
                _logger.LogInformation("Treasury: wallet {WalletId} is not a PSA; skipping physical merchant→PSA move for {Ref}.", ngnWallet.Id, reference);
                return;
            }

            try
            {
                await _flutterwave.FundWalletViaTransferAsync(new FundPsaViaTransferRequest(
                    AccountBank: "flutterwave",
                    AccountNumber: ngnWallet.BarterId,
                    Amount: amount,
                    Currency: "NGN",
                    Reference: reference,
                    Narration: narration), ct);
            }
            catch (FlutterwaveException ex) when (IsDuplicate(ex.RawBody, ex.Message))
            {
                _logger.LogInformation("Treasury: merchant→PSA {Ref} already executed (duplicate reference).", reference);
            }
        }

        // ---------------- Quidax leg (crypto + NGN sweep) ----------------

        /// <summary>Deliver bought crypto from the master account into the user's sub-account. Reference-idempotent.</summary>
        public async Task<string?> DeliverCryptoToSubAsync(string subAccountId, string currency, decimal amount, string reference, CancellationToken ct = default)
        {
            try
            {
                var w = await _quidax.CreateWithdrawalAsync("me", new CreateWithdrawalRequest(
                    Currency: currency,
                    Amount: amount.ToString(CultureInfo.InvariantCulture),
                    FundUid: subAccountId,
                    Reference: reference,
                    Narration: "Purchase delivery"), ct);
                return w.Id;
            }
            catch (QuidaxException ex) when (IsDuplicate(ex.RawBody, ex.Message))
            {
                _logger.LogInformation("Treasury: crypto delivery {Ref} already executed (duplicate reference).", reference);
                return null;
            }
        }

        /// <summary>
        /// Sweep NGN out of a sub-account into the master. Called the moment a sell fills so NGN
        /// only ever rests with the user for seconds, never as a balance they could see or use.
        /// </summary>
        public async Task<string?> SweepNgnFromSubAsync(string subAccountId, decimal amount, string reference, CancellationToken ct = default)
        {
            var master = await _quidax.GetMasterAccountAsync(ct);
            try
            {
                var w = await _quidax.CreateWithdrawalAsync(subAccountId, new CreateWithdrawalRequest(
                    Currency: _quidaxOptions.FiatCurrency,
                    Amount: amount.ToString(CultureInfo.InvariantCulture),
                    FundUid: master.Id,
                    Reference: reference,
                    Narration: "Proceeds sweep"), ct);
                return w.Id;
            }
            catch (QuidaxException ex) when (IsDuplicate(ex.RawBody, ex.Message))
            {
                _logger.LogInformation("Treasury: NGN sweep {Ref} already executed (duplicate reference).", reference);
                return null;
            }
        }

        private static bool IsDuplicate(string? rawBody, string message) =>
            (rawBody?.Contains("duplicate", StringComparison.OrdinalIgnoreCase) ?? false)
            || (rawBody?.Contains("taken", StringComparison.OrdinalIgnoreCase) ?? false)
            || (rawBody?.Contains("already exist", StringComparison.OrdinalIgnoreCase) ?? false)
            || message.Contains("duplicate", StringComparison.OrdinalIgnoreCase)
            || message.Contains("taken", StringComparison.OrdinalIgnoreCase);

        // ---------------- float management ----------------

        public sealed record FloatStatus(
            decimal QuidaxMasterNgn,
            decimal? FlutterwaveMerchantNgn,
            bool RebalanceConfigured,
            bool AutoRebalanceEnabled);

        /// <summary>Both sides of the float in one call — the treasury dashboard number.</summary>
        public async Task<FloatStatus> GetFloatStatusAsync(CancellationToken ct = default)
        {
            var masterWallet = await _quidax.GetWalletAsync("me", _quidaxOptions.FiatCurrency, ct);
            var masterNgn = ParseDecimal(masterWallet.Balance);

            decimal? flwNgn = null;
            try
            {
                var flwBalance = await _flutterwave.GetMainBalanceAsync("NGN", ct);
                flwNgn = flwBalance.AvailableBalance;
            }
            catch (FlutterwaveException ex)
            {
                _logger.LogWarning(ex, "Could not read FLW merchant balance for float status.");
            }

            return new FloatStatus(masterNgn, flwNgn, RebalanceConfigured(), _treasuryOptions.AutoRebalance);
        }

        /// <summary>
        /// Move NGN from the FLW merchant wallet to the Quidax master's NGN deposit account — a real
        /// interbank transfer that lands in minutes, not milliseconds. This is the "Flutterwave has
        /// the money but Quidax doesn't" fix.
        /// </summary>
        public async Task<string> RebalanceToQuidaxAsync(decimal amount, string reference, CancellationToken ct = default)
        {
            if (!RebalanceConfigured())
            {
                throw new InvalidOperationException("Treasury:QuidaxFundingBankCode / QuidaxFundingAccountNumber not configured.");
            }
            if (amount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(amount));
            }

            var transfer = await _flutterwave.CreateTransferAsync(new CreateTransferRequest(
                AccountBank: _treasuryOptions.QuidaxFundingBankCode,
                AccountNumber: _treasuryOptions.QuidaxFundingAccountNumber,
                Amount: amount,
                Currency: "NGN",
                Reference: reference,
                Narration: "Lisah float rebalance"), ct);

            _logger.LogWarning("Treasury: rebalance {Ref} of {Amount} NGN → Quidax initiated (FLW status {Status}). Funds land in minutes.",
                reference, amount, transfer.Status);
            return transfer.Reference;
        }

        /// <summary>
        /// Buy-time guard: is the master NGN float deep enough to execute this buy? Called BEFORE any
        /// hold or PSA move, so a shortfall costs the user nothing but a friendly retry message.
        /// If auto-rebalance is on (and cooled down, and FLW actually has the money), it also fires
        /// the top-up so the float is likely healthy on their retry.
        /// </summary>
        public async Task<(bool Ok, string? Message)> EnsureFloatForBuyAsync(decimal neededNgn, CancellationToken ct = default)
        {
            if (_treasuryOptions.SkipFloatCheck)
            {
                _logger.LogWarning("Treasury: float check SKIPPED (Treasury:SkipFloatCheck=true — dev/sandbox only).");
                return (true, null);
            }

            decimal masterNgn;
            try
            {
                var masterWallet = await _quidax.GetWalletAsync("me", _quidaxOptions.FiatCurrency, ct);
                masterNgn = ParseDecimal(masterWallet.Balance);
            }
            catch (QuidaxException ex)
            {
                _logger.LogWarning(ex, "Float check failed (Quidax unreachable); allowing the buy to proceed — Quidax will reject it itself if the float is short.");
                return (true, null);
            }

            if (masterNgn >= neededNgn)
            {
                return (true, null);
            }

            _logger.LogCritical("FLOAT SHORT: master has {Master} NGN, buy needs {Needed}. Top up the Quidax master (or enable Treasury:AutoRebalance).",
                masterNgn, neededNgn);

            if (_treasuryOptions.AutoRebalance && RebalanceConfigured())
            {
                bool shouldFire = false;
                lock (_rebalanceGate)
                {
                    if (DateTime.UtcNow - _lastAutoRebalanceUtc > TimeSpan.FromMinutes(_treasuryOptions.AutoRebalanceCooldownMinutes))
                    {
                        _lastAutoRebalanceUtc = DateTime.UtcNow;
                        shouldFire = true;
                    }
                }

                if (shouldFire)
                {
                    try
                    {
                        var shortfall = neededNgn - masterNgn;
                        var topUp = Math.Max(shortfall, _treasuryOptions.MinRebalanceAmount);

                        // Never try to move more than FLW actually holds.
                        var flw = await _flutterwave.GetMainBalanceAsync("NGN", ct);
                        if (flw.AvailableBalance < topUp)
                        {
                            topUp = flw.AvailableBalance;
                        }

                        if (topUp >= shortfall && topUp > 0)
                        {
                            await RebalanceToQuidaxAsync(topUp, $"REB-AUTO-{Guid.NewGuid():N}", ct);
                            return (false, "Our trading balance is being topped up — please try again in a few minutes.");
                        }

                        _logger.LogCritical("FLOAT SHORT and FLW merchant wallet can't cover it either (FLW {Flw}, shortfall {Shortfall}). Manual funding required.",
                            flw.AvailableBalance, shortfall);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Auto-rebalance attempt failed.");
                    }
                }
            }

            return (false, "Buying is briefly unavailable while we top up liquidity. Please try again shortly — nothing was charged.");
        }

        private bool RebalanceConfigured() =>
            !string.IsNullOrEmpty(_treasuryOptions.QuidaxFundingBankCode)
            && !string.IsNullOrEmpty(_treasuryOptions.QuidaxFundingAccountNumber);

        // ---------------- fee collection ----------------

        /// <summary>
        /// Collect a fee denominated in any currency out of a sub-account into the master
        /// (used for convert fees, which are taken in the FROM coin). Reference-idempotent.
        /// </summary>
        public async Task<string?> CollectFromSubAsync(string subAccountId, string currency, decimal amount, string reference, CancellationToken ct = default)
        {
            if (amount <= 0) return null;
            var master = await _quidax.GetMasterAccountAsync(ct);
            try
            {
                var w = await _quidax.CreateWithdrawalAsync(subAccountId, new CreateWithdrawalRequest(
                    Currency: currency,
                    Amount: amount.ToString(CultureInfo.InvariantCulture),
                    FundUid: master.Id,
                    Reference: reference,
                    Narration: "Platform fee"), ct);
                return w.Id;
            }
            catch (QuidaxException ex) when (IsDuplicate(ex.RawBody, ex.Message))
            {
                _logger.LogInformation("Treasury: fee collection {Ref} already executed (duplicate reference).", reference);
                return null;
            }
        }

        private static decimal ParseDecimal(string? s) =>
            decimal.TryParse(s, System.Globalization.NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;
    }
}
