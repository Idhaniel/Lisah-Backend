namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record WithdrawDto(decimal Amount, string Currency, string? BankCode, string AccountNumber, object? Meta);
}
