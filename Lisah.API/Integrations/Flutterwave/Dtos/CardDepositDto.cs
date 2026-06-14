namespace Lisah.API.Integrations.Flutterwave.Dtos
{
    public sealed record CardDepositDto(decimal Amount, string Currency);
    // For USD, set BankCode/AccountNumber per the corridor and pass beneficiary details in Meta.
}
