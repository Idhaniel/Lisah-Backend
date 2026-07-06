using Lisah.API.Data;
using Lisah.API.Entities;
using Lisah.API.Integrations.Flutterwave.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using static System.Net.WebRequestMethods;

namespace Lisah.API.Integrations.Flutterwave
{
    public class FlutterwaveService
    {
        private readonly HttpClient _http;
        private readonly LisahDbContext _db;
        private readonly FlutterwaveOptions _options;
        private readonly ILogger<FlutterwaveService> _logger;
        private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);


        public FlutterwaveService(HttpClient httpClient, LisahDbContext db, IOptions<FlutterwaveOptions> options,ILogger<FlutterwaveService> logger)
        {
            _http = httpClient;
            _db = db;
            _options = options.Value;
            _logger = logger;

            // Cloudflare in front of api.flutterwave.com bot-scores requests. .NET's HttpClient
            // sends NO User-Agent by default, which is the classic trigger for the
            // "Just a moment..." managed-challenge 403. Identify ourselves like a normal API client.
            if (!_http.DefaultRequestHeaders.UserAgent.Any())
            {
                _http.DefaultRequestHeaders.UserAgent.ParseAdd("LisahAPI/1.0 (+https://lisah.app)");
            }
            if (!_http.DefaultRequestHeaders.Accept.Any())
            {
                _http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            }
        }

        // Get Access Token with auto refreshing
        //public async Task<string> GetAccessTokenAsync()
        //{
        //    if (!string.IsNullOrEmpty(_token) &&
        //        DateTime.UtcNow < _expiresAt.AddMinutes(-1))
        //    {
        //        return _token;
        //    }

        //    var form = new Dictionary<string, string>
        //    {
        //        { "client_id", _config.ClientId },
        //        { "client_secret", _config.ClientSecret },
        //        { "grant_type", "client_credentials" }
        //    };

        //    var response = await _http.PostAsync(
        //        _config.TokenUrl,
        //        new FormUrlEncodedContent(form)
        //    );

        //    var json = await response.Content.ReadAsStringAsync();

        //    var result = JsonSerializer.Deserialize<TokenResponse>(json);

        //    _token = result.access_token;
        //    _expiresAt = DateTime.UtcNow.AddSeconds(result.expires_in);

        //    return _token;
        //}

        //public async Task<VirtualAccountEntity> CreateVirtualAccountForUser(int userId)
        //{
        //    var user = await _db.Users.FindAsync(userId);
        //    if (user is null)
        //    {
        //        throw new InvalidOperationException("User record not found.");
        //    }

        //    if (!user.IsKycVerified)
        //        throw new InvalidOperationException("User must complete KYC before a virtual account can be created.");

        //    var existing = await _db.VirtualAccounts
        //        .FirstOrDefaultAsync(x => x.UserId == userId);

        //    if (existing is not null)
        //        return existing; // check later

        //    var wallet = await _db.Wallets
        //        .FirstOrDefaultAsync(x => x.UserId == userId);

        //    if (wallet is null)
        //    {
        //        wallet = new WalletEntity
        //        {
        //            UserId = userId
        //        };

        //        _db.Wallets.Add(wallet);
        //        await _db.SaveChangesAsync();
        //    }

        //    var token = await GetAccessTokenAsync();

        //    _http.DefaultRequestHeaders.Authorization =
        //        new AuthenticationHeaderValue("Bearer", token);

        //    // Step 1: create or reuse Flutterwave customer
        //    var flutterwaveCustomerId = user.FlutterwaveCustomerId;
        //    if (string.IsNullOrEmpty(flutterwaveCustomerId))
        //    {
        //        flutterwaveCustomerId = await CreateFlutterwaveCustomerAsync(user);

        //        user.FlutterwaveCustomerId = flutterwaveCustomerId;
        //        await _db.SaveChangesAsync();
        //    }

        //    // Step 2: create the virtual account
        //    // reference: alphanumeric + hyphens, 6-42 chars
        //    var reference = $"va-{userId}-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";

        //    // BVN note: currently passing plaintext. for now sha in dev, just pass 11 digits. 
        //    // TODO: decrypt here once encryption is in place — e.g. _encryptionService.Decrypt(user.BvnHash)
        //    var plainBvn = user.BVN; // swap this out when encryption is ready


        //    var payload = new
        //    {
        //        customer_id = flutterwaveCustomerId,
        //        reference = reference,
        //        amount = 0,                // 0 = static account (accepts any amount)
        //        currency = "NGN",
        //        account_type = "static",
        //        narration = $"{user.FirstName} {user.LastName}",
        //        bvn = plainBvn
        //    };

        //    var idempotencyKey = $"va-{userId}-{Guid.NewGuid()}";

        //    var request = new HttpRequestMessage(HttpMethod.Post, "/virtual-accounts")
        //    {
        //        Content = new StringContent(
        //        JsonSerializer.Serialize(payload),
        //        Encoding.UTF8,
        //        "application/json"
        //    )
        //    };
        //    request.Headers.Add("X-Idempotency-Key", idempotencyKey);
        //    //request.Headers.Add("X-Scenario-Key", "issuer: approved");

        //    var httpResponse = await _http.SendAsync(request);
        //    var rawJson = await httpResponse.Content.ReadAsStringAsync();

        //    if (!httpResponse.IsSuccessStatusCode)
        //    {
        //        _logger.LogError(
        //            "Flutterwave virtual account creation failed for userId {UserId}. Status: {Status}. Body: {Body}",
        //            userId, (int)httpResponse.StatusCode, rawJson
        //        );
        //        throw new InvalidOperationException(
        //            $"Flutterwave rejected the virtual account request: {rawJson}"
        //        );
        //    }

        //    var fwResponse = JsonSerializer.Deserialize<FlutterwaveVirtualAccountResponseDto>(rawJson);

        //    if (fwResponse?.Status != "success" || fwResponse.Data is null)
        //    {
        //        _logger.LogError(
        //            "Flutterwave returned non-success status for userId {UserId}. Body: {Body}",
        //            userId, rawJson
        //        );
        //        throw new InvalidOperationException(
        //            $"Virtual account creation was not successful: {fwResponse?.Error?.Message ?? rawJson}"
        //        );
        //    }

        //    var data = fwResponse.Data;

        //    var virtualAccount = new VirtualAccountEntity
        //    {
        //        UserId = userId,
        //        FlutterwaveId = data.Id,
        //        AccountNumber = data.AccountNumber,
        //        AccountBankName = data.AccountBankName,
        //        Status = data.Status,
        //        Reference = data.Reference,
        //        CustomerReference = data.CustomerReference,
        //        CreatedAt = DateTime.UtcNow
        //    };

        //    _db.VirtualAccounts.Add(virtualAccount);
        //    await _db.SaveChangesAsync();

        //    return virtualAccount;
        //}

        //private async Task<string> CreateFlutterwaveCustomerAsync(UserEntity user)
        //{
        //    var payload = new
        //    {
        //        name = new
        //        {
        //            first = user.FirstName,
        //            last = user.LastName
        //        },
        //        email = user.Email
        //    };

        //    var idempotencyKey = $"cust-{user.Id}-{Guid.NewGuid()}";
        //    var request = new HttpRequestMessage(HttpMethod.Post, "/customers")
        //    {
        //        Content = new StringContent(
        //        JsonSerializer.Serialize(payload),
        //        Encoding.UTF8,
        //        "application/json"
        //    )
        //    };
        //    request.Headers.Add("X-Idempotency-Key", idempotencyKey);

        //    var httpResponse = await _http.SendAsync(request);
        //    var rawJson = await httpResponse.Content.ReadAsStringAsync();

        //    if (!httpResponse.IsSuccessStatusCode)
        //    {
        //        _logger.LogError(
        //            "Flutterwave customer creation failed for userId {UserId}. Status: {Status}. Body: {Body}",
        //            user.Id, (int)httpResponse.StatusCode, rawJson
        //        );
        //        throw new InvalidOperationException(
        //        $"Failed to create Flutterwave customer: {rawJson}"
        //    );
        //    }

        //    var fwResponse = JsonSerializer.Deserialize<FlutterwaveCustomerResponseDto>(rawJson);

        //    if (fwResponse?.Status != "success" || string.IsNullOrEmpty(fwResponse.Data?.Id))
        //    {
        //        _logger.LogError(
        //            "Flutterwave customer creation returned non-success for userId {UserId}. Body: {Body}",
        //            user.Id, rawJson
        //        );
        //        throw new InvalidOperationException("Customer creation with Flutterwave did not return a valid ID.");
        //    }

        //    return fwResponse.Data.Id;
        //}

        public Task<PsaData> CreateWalletAsync(CreatePsaRequest request, CancellationToken ct = default)
        {
            return PostAsync<CreatePsaRequest, PsaData>("/v3/payout-subaccounts", request, ct);
        }

        public Task<PsaData> GetWalletAsync(string accountReference, CancellationToken ct = default)
        {
            return GetAsync<PsaData>($"/v3/payout-subaccounts/{accountReference}", ct);
        }

        /// <summary>Static NUBAN the customer transfers to in order to fund their NGN wallet.</summary>
        public Task<StaticAccountData> GetStaticAccountAsync(string accountReference, CancellationToken ct = default)
        {
            return GetAsync<StaticAccountData>($"/v3/payout-subaccounts/{accountReference}/static-account", ct);
        }

        /// <summary>Real-time NGN balance held by Flutterwave for this wallet.</summary>
        public Task<PsaBalanceData> GetWalletBalanceAsync(string accountReference, CancellationToken ct = default)
        {
            return GetAsync<PsaBalanceData>($"/v3/payout-subaccounts/{accountReference}/balances", ct);
        }

        /// <summary>The MERCHANT (main) wallet balance for a currency — the FLW side of the float.</summary>
        public Task<MainBalanceData> GetMainBalanceAsync(string currency, CancellationToken ct = default)
        {
            return GetAsync<MainBalanceData>($"/v3/balances/{currency}", ct);
        }


        // ----------------------------Card deposits (collection) -----------------------------------

        /// <summary>
        /// Creates a hosted Flutterwave Standard checkout and returns the payment link.
        /// The customer pays by card here; money lands in your MAIN balance. You then move
        /// it into the customer's PSA on the verified charge.completed webhook.
        /// </summary>
        public Task<StandardPaymentData> CreateCardCheckoutAsync(StandardPaymentRequest request, CancellationToken ct = default)
        {
            return PostAsync<StandardPaymentRequest, StandardPaymentData>("/v3/payments", request, ct);
        }

        /// <summary>Re-verify a charge by its Flutterwave id before crediting anything. Never trust the webhook body alone.</summary>
        public Task<VerifyTransactionData> VerifyTransactionAsync(long flutterwaveId, CancellationToken ct = default)
        {
            return GetAsync<VerifyTransactionData>($"/v3/transactions/{flutterwaveId}/verify", ct);
        }

        /// <summary>Moves funds from your main balance into a customer's PSA (used to settle a verified card deposit).</summary>
        public Task<TransferData> FundWalletViaTransferAsync(FundPsaViaTransferRequest request, CancellationToken ct = default)
        {
            return PostAsync<FundPsaViaTransferRequest, TransferData>("/v3/transfers", request, ct);
        }

        // ---------------- Withdrawals ----------------

        /// <summary>
        /// Initiate a withdrawal. To debit a customer wallet, set DebitSubaccount to its account_reference.
        /// Result is asynchronous: the final state arrives via the transfer.completed webhook.
        /// </summary>
        public Task<TransferData> CreateTransferAsync(CreateTransferRequest request, CancellationToken ct = default)
        {
            // Test aid: "_PMCK"-suffixed references make FLW test-mode transfers complete instead of
            // hanging PENDING (per their testing docs). The webhook controller strips the suffix
            // before matching references, so the rest of the pipeline is untouched.
            if (_options.AppendTestMockSuffix && !request.Reference.EndsWith("_PMCK", StringComparison.Ordinal))
            {
                request = request with { Reference = $"{request.Reference}_PMCK" };
            }
            return PostAsync<CreateTransferRequest, TransferData>("/v3/transfers", request, ct);
        }

        /// <summary>
        /// TEST MODE simulator: POST /v3/payout-subaccounts/{ref}/fund-account. Goes through the
        /// standard envelope handling so a blocked/failed call THROWS instead of silently returning
        /// an HTML error page as a "result".
        /// </summary>
        public async Task<string> FundCustomerWalletAsync(FundCustomerWalletDto request, CancellationToken ct = default)
        {
            var body = new
            {
                currency = request.Currency,
                amount = request.Amount
            };
            using var response = await _http.PostAsJsonAsync($"/v3/payout-subaccounts/{request.Beneficiary}/fund-account", body, JsonOpts, ct);
            var raw = await response.Content.ReadAsStringAsync(ct);

            if (LooksLikeCloudflareChallenge(response, raw))
            {
                throw new FlutterwaveException(
                    "Payment provider blocked the request (Cloudflare challenge). See server logs for fixes.",
                    response.StatusCode, raw);
            }
            if (!response.IsSuccessStatusCode)
            {
                throw new FlutterwaveException("Mock funding failed at Flutterwave.", response.StatusCode, raw);
            }
            return raw; // JSON like {"status":"success","message":"Successfully funded NGN wallet.","data":null}
        }

        private static bool LooksLikeCloudflareChallenge(HttpResponseMessage response, string raw) =>
            (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 503)
            && raw.TrimStart().StartsWith("<", StringComparison.Ordinal)
            && (raw.Contains("challenges.cloudflare.com", StringComparison.OrdinalIgnoreCase)
                || raw.Contains("Just a moment", StringComparison.OrdinalIgnoreCase));

        private async Task<TData> GetAsync<TData>(string path, CancellationToken ct)
        {
            using var response = await _http.GetAsync(path, ct);
            return await ReadEnvelopeAsync<TData>(response, ct);
        }

        private async Task<TData> PostAsync<TReq, TData>(string path, TReq body, CancellationToken ct)
        {
            // PostAsJsonAsync serializes the body AND sets Content-Type: application/json on the content.
            using var response = await _http.PostAsJsonAsync(path, body, JsonOpts, ct);
            return await ReadEnvelopeAsync<TData>(response, ct);
        }

        private async Task<TData> ReadEnvelopeAsync<TData>(HttpResponseMessage response, CancellationToken ct)
        {
            var raw = await response.Content.ReadAsStringAsync(ct);

            if (LooksLikeCloudflareChallenge(response, raw))
            {
                _logger.LogError("Flutterwave request blocked by a Cloudflare challenge ({Status}). " +
                    "Fixes: ensure a User-Agent header is sent (now set by default), avoid flagged egress IPs " +
                    "(VPNs/some datacenters), and if it persists ask FLW support to allowlist your server IP.",
                    (int)response.StatusCode);
                throw new FlutterwaveException(
                    "Payment provider blocked the request (Cloudflare challenge). See server logs for fixes.",
                    response.StatusCode, raw);
            }

            FlwEnvelope<TData>? envelope = null;
            try
            {
                envelope = JsonSerializer.Deserialize<FlwEnvelope<TData>>(raw, JsonOpts);
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Flutterwave returned unparseable body. Status {Status}. Body: {Body}",
                    response.StatusCode, raw);
                throw new FlutterwaveException("Unexpected response from payment provider.", response.StatusCode, raw, ex);
            }

            if (!response.IsSuccessStatusCode || envelope is null || !string.Equals(envelope.Status, "success", StringComparison.OrdinalIgnoreCase))
            {
                var message = envelope?.Message ?? "Payment provider error.";
                _logger.LogWarning("Flutterwave call failed. Status {Status}. Message: {Message}. Body: {Body}",
                    response.StatusCode, message, raw);
                throw new FlutterwaveException(message, response.StatusCode, raw);
            }

            if (envelope.Data is null)
                throw new FlutterwaveException("Payment provider returned no data.", response.StatusCode, raw);

            return envelope.Data;
        }
    }
}
