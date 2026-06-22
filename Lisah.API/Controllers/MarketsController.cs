using Lisah.API.Dtos;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Integrations.Quidax.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using Microsoft.Extensions.Options;

namespace Lisah.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class MarketsController : ControllerBase
    {
        private readonly QuidaxService _quidaxService;
        private readonly ILogger<MarketsController> _logger;
        private readonly string _fiat;

        public MarketsController(QuidaxService quidaxService, IOptions<QuidaxOptions> quidaxOptions, ILogger<MarketsController> logger)
        {
            _quidaxService = quidaxService;
            _fiat = quidaxOptions.Value.FiatCurrency.ToLowerInvariant();
            _logger = logger;
        }

        /// <summary>
        /// List tradeable markets with live prices.
        /// </summary>
        /// <remarks>
        /// Returns ticker data (last, buy, sell, high, low, 24h change, volume) for every market quoted in the
        /// given currency, sorted by volume. Defaults to the platform fiat (NGN); pass <c>quote</c> to switch
        /// (e.g. <c>usdt</c> for crypto-to-crypto pairs).
        /// </remarks>
        /// <param name="quote">Quote currency to filter by, lowercase. Defaults to the platform fiat.</param>
        /// <response code="200">Markets returned.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable.</response>
        [HttpGet]
        public async Task<ActionResult<ApiResponseDto>> GetMarkets([FromQuery] string? quote, CancellationToken ct)
        {
            var quoteUnit = (quote ?? _fiat).ToLowerInvariant();
            try
            {
                var tickers = await _quidaxService.GetTickersAsync(ct);

                var markets = tickers
                    .Where(kv => kv.Key.EndsWith(quoteUnit, StringComparison.Ordinal) && kv.Key.Length > quoteUnit.Length)
                    .Select(kv => ToMarketDto(kv.Key, quoteUnit, kv.Value.Ticker, kv.Value.At))
                    .OrderByDescending(m => m.VolumeQuote)
                    .ToList();

                return Ok(new SuccessResponseDto<object> { Data = markets, StatusCode = StatusCodes.Status200OK });
            }
            catch (QuidaxException ex) { return MapError(ex); }
        }

        /// <summary>
        /// List the coins a user can buy or sell.
        /// </summary>
        /// <remarks>
        /// Returns the supported assets quoted against the platform fiat, each with its symbol and latest price,
        /// suitable for populating a coin picker.
        /// </remarks>
        /// <response code="200">Supported coins returned.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable.</response>
        [HttpGet("supported")]
        public async Task<ActionResult<ApiResponseDto>> GetSupported(CancellationToken ct)
        {
            try
            {
                var tickers = await _quidaxService.GetTickersAsync(ct);

                var coins = tickers
                    .Where(kv => kv.Key.EndsWith(_fiat, StringComparison.Ordinal) && kv.Key.Length > _fiat.Length)
                    .Select(kv =>
                    {
                        var symbol = kv.Key[..^_fiat.Length]; // strip the fiat suffix -> base coin
                        return new
                        {
                            symbol = symbol.ToUpperInvariant(),
                            currency = symbol,
                            market = kv.Key,
                            lastPrice = kv.Value.Ticker.Last
                        };
                    })
                    .OrderBy(c => c.symbol)
                    .ToList();

                return Ok(new SuccessResponseDto<object> { Data = coins, StatusCode = StatusCodes.Status200OK });
            }
            catch (QuidaxException ex) { return MapError(ex); }
        }

        /// <summary>
        /// Get live prices for a single market.
        /// </summary>
        /// <remarks>
        /// Returns ticker data for one market pair, e.g. <c>btcngn</c>. The market id is case-insensitive.
        /// </remarks>
        /// <param name="market">Market pair id, e.g. <c>btcngn</c>.</param>
        /// <response code="200">Market returned.</response>
        /// <response code="404">No market with that id.</response>
        /// <response code="401">Missing or invalid JWT.</response>
        /// <response code="503">Quidax was temporarily unavailable.</response>
        [HttpGet("{market}")]
        public async Task<ActionResult<ApiResponseDto>> GetMarket(string market, CancellationToken ct)
        {
            market = market.ToLowerInvariant();
            try
            {
                var tickers = await _quidaxService.GetTickersAsync(ct);
                if (!tickers.TryGetValue(market, out MarketTickerEntry? entry))
                {
                    return NotFound(new ErrorResponseDto<string> { Errors = "Market not found", StatusCode = 404 });
                }

                var quoteUnit = market.EndsWith(_fiat, StringComparison.Ordinal) ? _fiat : market[^3..];
                return Ok(new SuccessResponseDto<object>
                {
                    Data = ToMarketDto(market, quoteUnit, entry.Ticker, entry.At),
                    StatusCode = 200
                });
            }
            catch (QuidaxException ex)
            { 
                return MapError(ex);
            }
        }

        // ---- helpers ----

        private static MarketDto ToMarketDto(string market, string quoteUnit, TickerData t, long at)
        {
            if (t is null)
            {
                return new MarketDto(market, "", quoteUnit.ToUpperInvariant(), 0, 0, 0, 0, 0, 0, null, 0,DateTimeOffset.FromUnixTimeMilliseconds(at).UtcDateTime);
            }

            var baseUnit = market.EndsWith(quoteUnit, StringComparison.Ordinal) ? market[..^quoteUnit.Length] : market;
            var open = t.Open;
            var last = t.Last;
            decimal? changePct = open > 0 ? Math.Round((last - open) / open * 100m, 2) : null;

            return new MarketDto(
                Market: market,
                Base: baseUnit.ToUpperInvariant(),
                Quote: quoteUnit.ToUpperInvariant(),
                Last: last,
                Buy: t.Buy,
                Sell: t.Sell,
                High: t.High,
                Low: t.Low,
                Open: open,
                ChangePercent: changePct,
                VolumeQuote: t.Vol,
                At: DateTimeOffset.FromUnixTimeMilliseconds(at).UtcDateTime);
        }

        private static decimal ParseDecimal(string? s) =>
            decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;

        private ActionResult<ApiResponseDto> MapError(QuidaxException ex)
        {
            _logger.LogWarning(ex, "Quidax markets call failed: {Status}", ex.StatusCode);
            var code = ex.IsTransient ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status400BadRequest;
            return StatusCode(code, new ErrorResponseDto<string> { Errors = ex.Message, StatusCode = code });
        }
    }
}
