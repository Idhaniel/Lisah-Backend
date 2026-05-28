using Lisah.API.Data;
using Lisah.API.Dtos.Flutterwave;
using Lisah.API.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Lisah.API.Services
{
    public class FlutterwaveService
    {
        private readonly HttpClient _http;
        private readonly FlutterwaveOptions _config;
        private readonly LisahDbContext _db;
        private readonly ILogger<FlutterwaveService> _logger;

        private string _token;
        private DateTime _expiresAt;

        public FlutterwaveService(
            HttpClient httpClient,
            IOptions<FlutterwaveOptions> config,
            LisahDbContext db,
            ILogger<FlutterwaveService> logger
            )
        {
            _http = httpClient;
            _config = config.Value;
            _db = db;
            _logger = logger;
        }

        // Get Access Token with auto refreshing
        public async Task<string> GetAccessTokenAsync()
        {
            if (!string.IsNullOrEmpty(_token) &&
                DateTime.UtcNow < _expiresAt.AddMinutes(-1))
            {
                return _token;
            }

            var form = new Dictionary<string, string>
            {
                { "client_id", _config.ClientId },
                { "client_secret", _config.ClientSecret },
                { "grant_type", "client_credentials" }
            };

            var response = await _http.PostAsync(
                _config.TokenUrl,
                new FormUrlEncodedContent(form)
            );

            var json = await response.Content.ReadAsStringAsync();

            var result = JsonSerializer.Deserialize<TokenResponse>(json);

            _token = result.access_token;
            _expiresAt = DateTime.UtcNow.AddSeconds(result.expires_in);

            return _token;
        }

        public async Task<VirtualAccountEntity> CreateVirtualAccountForUser(int userId)
        {
            var user = await _db.Users.FindAsync(userId);
            if (user is null)
            {
                throw new InvalidOperationException("User record not found.");
            }

            if (!user.IsKycVerified)
                throw new InvalidOperationException("User must complete KYC before a virtual account can be created.");

            var existing = await _db.VirtualAccounts
                .FirstOrDefaultAsync(x => x.UserId == userId);

            if (existing is not null)
                return existing; // check later

            var wallet = await _db.Wallets
                .FirstOrDefaultAsync(x => x.UserId == userId);

            if (wallet is null)
            {
                wallet = new WalletEntity
                {
                    UserId = userId
                };

                _db.Wallets.Add(wallet);
                await _db.SaveChangesAsync();
            }

            var token = await GetAccessTokenAsync();

            _http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", token);

            // Step 1: create or reuse Flutterwave customer
            var flutterwaveCustomerId = user.FlutterwaveCustomerId;
            if (string.IsNullOrEmpty(flutterwaveCustomerId))
            {
                flutterwaveCustomerId = await CreateFlutterwaveCustomerAsync(user);

                user.FlutterwaveCustomerId = flutterwaveCustomerId;
                await _db.SaveChangesAsync();
            }

            // Step 2: create the virtual account
            // reference: alphanumeric + hyphens, 6-42 chars
            var reference = $"va-{userId}-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";

            // BVN note: currently passing plaintext. 
            // TODO: decrypt here once encryption is in place — e.g. _encryptionService.Decrypt(user.BvnHash)
            // For testing you can pass any 11-digit number like "12345678901"
            var plainBvn = user.BVN; // swap this out when encryption is ready


            var payload = new
            {
                customer_id = flutterwaveCustomerId,
                reference = reference,
                amount = 0,                // 0 = static account (accepts any amount)
                currency = "NGN",
                account_type = "static",
                narration = $"{user.FirstName} {user.LastName}",
                bvn = plainBvn
            };

            var idempotencyKey = $"va-{userId}-{Guid.NewGuid()}";

            var request = new HttpRequestMessage(HttpMethod.Post, "/virtual-accounts")
            {
                Content = new StringContent(
                JsonSerializer.Serialize(payload),
                Encoding.UTF8,
                "application/json"
            )
            };
            request.Headers.Add("X-Idempotency-Key", idempotencyKey);
            //request.Headers.Add("X-Scenario-Key", "issuer: approved");

            var httpResponse = await _http.SendAsync(request);
            var rawJson = await httpResponse.Content.ReadAsStringAsync();

            if (!httpResponse.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Flutterwave virtual account creation failed for userId {UserId}. Status: {Status}. Body: {Body}",
                    userId, (int)httpResponse.StatusCode, rawJson
                );
                throw new InvalidOperationException(
                    $"Flutterwave rejected the virtual account request: {rawJson}"
                );
            }

            var fwResponse = JsonSerializer.Deserialize<FlutterwaveVirtualAccountResponseDto>(rawJson);

            if (fwResponse?.Status != "success" || fwResponse.Data is null)
            {
                _logger.LogError(
                    "Flutterwave returned non-success status for userId {UserId}. Body: {Body}",
                    userId, rawJson
                );
                throw new InvalidOperationException(
                    $"Virtual account creation was not successful: {fwResponse?.Error?.Message ?? rawJson}"
                );
            }

            var data = fwResponse.Data;

            var virtualAccount = new VirtualAccountEntity
            {
                UserId = userId,
                FlutterwaveId = data.Id,
                AccountNumber = data.AccountNumber,
                AccountBankName = data.AccountBankName,
                Status = data.Status,
                Reference = data.Reference,
                CustomerReference = data.CustomerReference,
                CreatedAt = DateTime.UtcNow
            };

            _db.VirtualAccounts.Add(virtualAccount);
            await _db.SaveChangesAsync();

            return virtualAccount;
        }

        private async Task<string> CreateFlutterwaveCustomerAsync(UserEntity user)
        {
            var payload = new
            {
                name = new
                {
                    first = user.FirstName,
                    last = user.LastName
                },
                email = user.Email
            };

            var idempotencyKey = $"cust-{user.Id}-{Guid.NewGuid()}";
            var request = new HttpRequestMessage(HttpMethod.Post, "/customers")
            {
                Content = new StringContent(
                JsonSerializer.Serialize(payload),
                Encoding.UTF8,
                "application/json"
            )
            };
            request.Headers.Add("X-Idempotency-Key", idempotencyKey);

            var httpResponse = await _http.SendAsync(request);
            var rawJson = await httpResponse.Content.ReadAsStringAsync();

            if (!httpResponse.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Flutterwave customer creation failed for userId {UserId}. Status: {Status}. Body: {Body}",
                    user.Id, (int)httpResponse.StatusCode, rawJson
                );
                throw new InvalidOperationException(
                $"Failed to create Flutterwave customer: {rawJson}"
            );
            }

            var fwResponse = JsonSerializer.Deserialize<FlutterwaveCustomerResponseDto>(rawJson);

            if (fwResponse?.Status != "success" || string.IsNullOrEmpty(fwResponse.Data?.Id))
            {
                _logger.LogError(
                    "Flutterwave customer creation returned non-success for userId {UserId}. Body: {Body}",
                    user.Id, rawJson
                );
                throw new InvalidOperationException("Customer creation with Flutterwave did not return a valid ID.");
            }

            return fwResponse.Data.Id;
        }
    }
}
