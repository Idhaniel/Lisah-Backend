using Lisah.API.Data;
using Lisah.API.Dtos;
using Lisah.API.Entities;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Claims;

namespace Lisah.API.Controllers
{
    /// <summary>
    /// The two endpoints a client can hammer on every screen: who am I, and what do I have.
    /// Both are safe under any KYC state — pre-KYC users just get empty holdings.
    /// </summary>
    [Route("api/account")]
    [ApiController]
    [Authorize]
    public class AccountController : ControllerBase
    {
        private readonly LisahDbContext _dbContext;
        private readonly QuidaxService _quidaxService;
        private readonly AssetLockService _locks;
        private readonly ILogger<AccountController> _logger;

        public AccountController(LisahDbContext dbContext, QuidaxService quidaxService, AssetLockService locks, ILogger<AccountController> logger)
        {
            _dbContext = dbContext;
            _quidaxService = quidaxService;
            _locks = locks;
            _logger = logger;
        }

        /// <summary>
        /// The signed-in user's profile and onboarding state.
        /// </summary>
        /// <remarks>
        /// Cheap and side-effect free — designed for the client to call on app open / focus. The
        /// <c>isEmailVerified</c> / <c>isKycVerified</c> / <c>hasNgnWallet</c> flags tell the frontend
        /// exactly which onboarding screen (if any) to route to.
        /// </remarks>
        /// <response code="200">Profile returned.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        [HttpGet("me")]
        public async Task<ActionResult<ApiResponseDto>> Me(CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var user = await _dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null)
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var ngnWallet = await _dbContext.Wallets.AsNoTracking()
                .Where(w => w.UserId == userId && w.Currency == "NGN")
                .Select(w => new { w.Nuban, w.BankName })
                .FirstOrDefaultAsync(ct);
            var hasCryptoAccount = await _dbContext.QuidaxAccounts.AnyAsync(a => a.UserId == userId, ct);

            return Ok(new SuccessResponseDto<object>
            {
                Data = new
                {
                    user.Id,
                    user.Username,
                    user.Email,
                    firstName = user.FirstName,
                    lastName = user.LastName,
                    phoneNo = user.PhoneNo,
                    isEmailVerified = user.IsEmailVerified,
                    isPhoneVerified = user.IsPhoneVerified,
                    isKycVerified = user.IsKycVerified,
                    hasNgnWallet = ngnWallet is not null,
                    // The deposit account details live in OUR DB, so including them here is free —
                    // the frontend can show "fund via bank transfer" without a second call.
                    // Anything requiring provider round-trips (balances, crypto holdings) stays in
                    // GET /api/account/balances by design: /me must stay cheap enough to call on
                    // every app open.
                    ngnAccount = ngnWallet is null ? null : new { accountNumber = ngnWallet.Nuban, bankName = ngnWallet.BankName },
                    hasCryptoAccount
                },
                StatusCode = 200
            });
        }

        /// <summary>
        /// Everything the user holds, in one call: fiat wallets, crypto holdings with locked/available
        /// splits, and portfolio totals in NGN.
        /// </summary>
        /// <remarks>
        /// Fiat comes from our authoritative ledger (no provider round-trip). Crypto comes from the
        /// user's Quidax sub-account, with each asset split into total / locked / available using the
        /// lock book, plus its NGN value from Quidax's converted balance. If Quidax is briefly down,
        /// fiat still returns and <c>crypto.unavailable</c> is flagged instead of failing the whole call.
        /// </remarks>
        /// <response code="200">Balances returned.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        [HttpGet("balances")]
        public async Task<ActionResult<ApiResponseDto>> Balances(CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            // ---- fiat: our ledger is the source of truth ----
            var fiat = await _dbContext.Wallets
                .Where(w => w.UserId == userId)
                .Select(w => new { currency = w.Currency, balance = w.Balance, accountNumber = w.Nuban, bankName = w.BankName })
                .ToListAsync(ct);

            var fiatNgn = fiat.Where(f => f.currency == "NGN").Sum(f => f.balance);

            // ---- crypto: Quidax sub-account balances split by the lock book ----
            var cryptoHoldings = new List<object>();
            decimal cryptoValueNgn = 0m;
            bool cryptoUnavailable = false;

            var account = await _dbContext.QuidaxAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId, ct);
            if (account is not null)
            {
                try
                {
                    var wallets = await _quidaxService.GetWalletsAsync(account.QuidaxUserId, ct);
                    foreach (var w in wallets.Where(w => w.IsCrypto))
                    {
                        var total = ParseDecimal(w.Balance);
                        if (total <= 0) continue;

                        var locked = await _locks.GetLockedQuantityAsync(userId, AssetType.Crypto, w.Currency, ct);
                        if (locked > total) locked = total; // custodian drift guard
                        var valueNgn = ParseDecimal(w.ConvertedBalance);
                        cryptoValueNgn += valueNgn;

                        cryptoHoldings.Add(new
                        {
                            symbol = w.Currency.ToUpperInvariant(),
                            total,
                            locked,
                            available = total - locked,
                            valueNgn,
                            valueCurrency = w.ReferenceCurrency
                        });
                    }
                }
                catch (QuidaxException ex)
                {
                    _logger.LogWarning(ex, "Balances: Quidax unavailable for user {UserId}; returning fiat only.", userId);
                    cryptoUnavailable = true;
                }
            }

            return Ok(new SuccessResponseDto<object>
            {
                Data = new
                {
                    fiat,
                    crypto = new { holdings = cryptoHoldings, unavailable = cryptoUnavailable },
                    totals = new
                    {
                        fiatNgn,
                        cryptoValueNgn,
                        portfolioNgn = fiatNgn + cryptoValueNgn
                    }
                },
                StatusCode = 200
            });
        }

        // ---------------- helpers ----------------

        private bool TryGetUserId(out int userId)
        {
            userId = 0;
            var sub = User.FindFirstValue(ClaimTypes.NameIdentifier);
            return int.TryParse(sub, out userId);
        }

        private static decimal ParseDecimal(string? s) =>
            decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;

        private static ErrorResponseDto<string> Error(string message, int status)
        {
            return new() { Errors = message, StatusCode = status };
        }
    }
}
