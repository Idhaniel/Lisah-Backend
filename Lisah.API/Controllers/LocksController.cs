using Lisah.API.Data;
using Lisah.API.Dtos;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Security.Claims;

namespace Lisah.API.Controllers
{
    /// <summary>
    /// Time-locks over assets the user holds. Buys can auto-lock (pass <c>lockDays</c> at purchase);
    /// this controller covers everything else: locking already-held assets manually, viewing the
    /// lock book, and releasing matured locks. Asset-type agnostic — NG/US stocks will reuse these
    /// endpoints untouched once a broker integration lands.
    /// </summary>
    [Route("api/locks")]
    [ApiController]
    [Authorize(Policy = "RequireKycComplete")]
    public class LocksController : ControllerBase
    {
        private readonly LisahDbContext _dbContext;
        private readonly AssetLockService _locks;
        private readonly QuidaxService _quidaxService;
        private readonly QuidaxOptions _options;
        private readonly ILogger<LocksController> _logger;

        public LocksController(LisahDbContext dbContext, AssetLockService locks, QuidaxService quidaxService, IOptions<QuidaxOptions> options, ILogger<LocksController> logger)
        {
            _dbContext = dbContext;
            _locks = locks;
            _quidaxService = quidaxService;
            _options = options.Value;
            _logger = logger;
        }

        /// <summary>
        /// Manually lock a quantity of an asset the user already holds.
        /// </summary>
        /// <remarks>
        /// For crypto, the quantity is validated against the user's current Quidax balance minus what's
        /// already locked — you can't lock more than you hold, and you can't double-lock the same coins.
        /// Locks cannot be broken early by design: that's the product.
        /// </remarks>
        /// <response code="200">Lock created.</response>
        /// <response code="400">Invalid quantity/days, or quantity exceeds unlocked holdings.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable.</response>
        [HttpPost]
        public async Task<ActionResult<ApiResponseDto>> CreateLock([FromBody] CreateLockDto request, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            if (request.Quantity <= 0)
            {
                return BadRequest(Error("Quantity must be positive", 400));
            }
            if (request.LockDays < _options.MinLockDays || request.LockDays > _options.MaxLockDays)
            {
                return BadRequest(Error($"lockDays must be between {_options.MinLockDays} and {_options.MaxLockDays}", 400));
            }
            if (string.IsNullOrWhiteSpace(request.Symbol))
            {
                return BadRequest(Error("Symbol is required", 400));
            }

            if (request.AssetType != AssetType.Crypto)
            {
                // The table and service already support stocks; what's missing is a custodian to
                // verify holdings against. Flip this on when the broker integration lands.
                return BadRequest(Error("Only crypto locks are supported for now — stocks are coming", 400));
            }

            // Verify the user actually holds this much UNLOCKED quantity at Quidax.
            var account = await _dbContext.QuidaxAccounts.FirstOrDefaultAsync(a => a.UserId == userId, ct);
            if (account is null)
            {
                return BadRequest(Error("No crypto account yet — buy something first", 400));
            }

            var symbol = request.Symbol.Trim().ToLowerInvariant();
            try
            {
                var wallet = await _quidaxService.GetWalletAsync(account.QuidaxUserId, symbol, ct);
                var total = decimal.TryParse(wallet.Balance, NumberStyles.Any, CultureInfo.InvariantCulture, out var b) ? b : 0m;
                var available = await _locks.GetAvailableQuantityAsync(userId, AssetType.Crypto, symbol, total, ct);
                if (request.Quantity > available)
                {
                    return BadRequest(Error($"Quantity exceeds available (unlocked) balance of {available} {symbol.ToUpperInvariant()}", 400));
                }
            }
            catch (QuidaxException ex)
            {
                var code = ex.IsTransient ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status400BadRequest;
                return StatusCode(code, new ErrorResponseDto<string> { Errors = ex.Message, StatusCode = code });
            }

            var result = await _locks.CreateLockAsync(
                userId, AssetType.Crypto, symbol, request.Quantity,
                unlockAtUtc: DateTime.UtcNow.AddDays(request.LockDays),
                source: AssetLockSource.Manual,
                note: request.Note, ct: ct);

            if (result.Lock is null)
            {
                return BadRequest(Error(result.Error ?? "Could not create lock", 400));
            }

            return Ok(new SuccessResponseDto<object>
            {
                Data = Shape(result.Lock),
                StatusCode = 200
            });
        }

        /// <summary>
        /// List the user's locks. Active first, then released.
        /// </summary>
        /// <param name="symbol">Optional filter, e.g. <c>btc</c>.</param>
        /// <response code="200">Locks returned.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        [HttpGet]
        public async Task<ActionResult<ApiResponseDto>> GetLocks([FromQuery] string? symbol, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var query = _dbContext.AssetLocks.Where(l => l.UserId == userId);
            if (!string.IsNullOrWhiteSpace(symbol))
            {
                var s = symbol.Trim().ToLowerInvariant();
                query = query.Where(l => l.Symbol == s);
            }

            var locks = await query
                .OrderBy(l => l.Status)
                .ThenByDescending(l => l.LockedAt)
                .Take(200)
                .ToListAsync(ct);

            return Ok(new SuccessResponseDto<object>
            {
                Data = locks.Select(Shape).ToList(),
                StatusCode = 200
            });
        }

        /// <summary>
        /// Get one lock by id.
        /// </summary>
        /// <response code="200">Lock returned.</response>
        /// <response code="400">No lock with that id for this user.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        [HttpGet("{id:long}")]
        public async Task<ActionResult<ApiResponseDto>> GetLock(long id, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var entity = await _dbContext.AssetLocks.FirstOrDefaultAsync(l => l.Id == id && l.UserId == userId, ct);
            if (entity is null)
            {
                return BadRequest(Error("Lock not found", 400));
            }

            return Ok(new SuccessResponseDto<object> { Data = Shape(entity), StatusCode = 200 });
        }

        /// <summary>
        /// Release a matured lock.
        /// </summary>
        /// <remarks>
        /// This is bookkeeping: a matured lock already stops restricting the balance the moment
        /// <c>unlockAt</c> passes. Releasing before maturity is refused — early breaking isn't a thing.
        /// </remarks>
        /// <response code="200">Lock released (idempotent if already released).</response>
        /// <response code="400">Lock not found or not yet matured.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        [HttpPost("{id:long}/release")]
        public async Task<ActionResult<ApiResponseDto>> Release(long id, CancellationToken ct)
        {
            if (!TryGetUserId(out int userId))
            {
                return Unauthorized(Error("Invalid token", 401));
            }

            var (ok, error) = await _locks.ReleaseAsync(userId, id, ct);
            if (!ok)
            {
                return BadRequest(Error(error ?? "Could not release lock", 400));
            }

            return Ok(new SuccessResponseDto<object> { Data = new { id, status = "Released" }, StatusCode = 200 });
        }

        // ---------------- helpers ----------------

        private static object Shape(Entities.AssetLockEntity l) => new
        {
            l.Id,
            assetType = l.AssetType.ToString(),
            symbol = l.AssetType == AssetType.Crypto ? l.Symbol.ToUpperInvariant() : l.Symbol,
            l.Quantity,
            l.Provider,
            source = l.Source.ToString(),
            l.SourceReference,
            status = l.Status.ToString(),
            matured = l.UnlockAt <= DateTime.UtcNow,
            l.LockedAt,
            l.UnlockAt,
            l.ReleasedAt,
            l.Note
        };

        private bool TryGetUserId(out int userId)
        {
            userId = 0;
            var sub = User.FindFirstValue(ClaimTypes.NameIdentifier);
            return int.TryParse(sub, out userId);
        }

        private static ErrorResponseDto<string> Error(string message, int status)
        {
            return new() { Errors = message, StatusCode = status };
        }
    }
}
