namespace Lisah.API.Integrations.Quidax.Dtos
{
    public sealed record MarketDto(
        string Market, 
        string Base, 
        string Quote,
        decimal Last, 
        decimal Buy, 
        decimal Sell, 
        decimal High, 
        decimal Low, 
        decimal Open,
        decimal? ChangePercent, 
        decimal VolumeQuote, 
        DateTime At
        );
}
