using System.Text.Json.Serialization;

namespace Lisah.API.Integrations.Quidax.Dtos
{
    // /markets/tickers returns data as a MAP keyed by market id ("btcngn" -> { at, ticker }).
    public sealed record MarketTickerEntry(
        [property: JsonPropertyName("at")] long At,
        [property: JsonPropertyName("ticker")] TickerData Ticker);

}
