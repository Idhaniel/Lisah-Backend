using Lisah.API.Dtos.Flutterwave;

namespace Lisah.API.Interfaces
{
    public interface IFlutterwaveWebhookService
    {
        bool IsValidSignature(string rawBody, string signature);
        Task ProcessAsync(FlutterwaveWebhookDto payload);
    }
}
