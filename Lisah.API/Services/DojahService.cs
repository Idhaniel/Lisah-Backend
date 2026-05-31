using Lisah.API.Dtos.DojahKyc;
using Lisah.API.Exceptions;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;


namespace Lisah.API.Services
{
    public class DojahService
    {
        private readonly HttpClient _http;
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true,
        };

        public DojahService(HttpClient http, IConfiguration config)
        {
            _http = http;
            _http.BaseAddress = new Uri(config["Dojah:BaseUrl"]);
            _http.Timeout = TimeSpan.FromSeconds(30);
            _http.DefaultRequestHeaders.Add("AppId", config["Dojah:AppId"]);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", config["Dojah:SecretKey"]);
        }

        //public async Task<LivenessResult> CheckLivenessAsync(string selfieBase64)
        //{
        //    var env = await PostAsync<LivenessEntity>("/api/v1/ml/liveness/", new { image = selfieBase64 });
        //    return env.Entity.Liveness;
        //}
        public async Task<LivenessEntity> CheckLivenessAsync(string selfieBase64)
        {
            var env = await PostAsync<LivenessEntity>("/api/v1/ml/liveness/", new { image = selfieBase64 });
            return env.Entity;
        }

        public async Task<BvnVerifyEntity> VerifyBvnWithSelfieAsync(string bvn, string selfieBase64)
        {
            var env = await PostAsync<BvnVerifyEntity>("/api/v1/kyc/bvn/verify", new { bvn, selfie_image = selfieBase64 });
            return env.Entity;
        }

        public async Task<VerificationDetailsEntity> GetVerificationByReferenceAsync(string referenceId)
        {
            var res = await _http.GetAsync($"/api/v1/kyc/verification?reference_id={Uri.EscapeDataString(referenceId)}");
            var raw = await res.Content.ReadAsStringAsync();

            if (!res.IsSuccessStatusCode)
            {
                // reuse the same error-mapping logic as PostAsync; or just throw a generic
                throw new DojahException(res.StatusCode, null, "Couldn't fetch verification result. Please try again.");
            }

            var env = JsonSerializer.Deserialize<DojahEnvelope<VerificationDetailsEntity>>(raw,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return env!.Entity;
        }

        private async Task<DojahEnvelope<T>> PostAsync<T>(string path, object body)
        {
            HttpResponseMessage res;
            try 
            { 
                res = await _http.PostAsJsonAsync(path, body); 
            }
            catch (TaskCanceledException) 
            { 
                throw new DojahException(0, null, "Verification request timed out. Please try again."); 
            }
            catch (HttpRequestException) 
            { 
                throw new DojahException(0, null, "Couldn't reach verification service. Please try again.");
            }

            var raw = await res.Content.ReadAsStringAsync();

            if (!res.IsSuccessStatusCode)
            {
                string? dojahErr = null;
                try { dojahErr = JsonDocument.Parse(raw).RootElement.GetProperty("error").GetString(); } catch { }

                string userMessage = (int)res.StatusCode switch
                {
                    400 => dojahErr ?? "Invalid verification details.",
                    401 => "Verification service authentication failed.",                          // not user problem, its our own validation to dojah api failing
                    402 => "Verification service temporarily unavailable. Please try again later.", // Dojah balance
                    404 => dojahErr ?? "Verification details not found.",
                    424 => "Verification provider is temporarily unavailable.",                    // Dojah upstream
                    429 => "Too many attempts. Please wait a moment and try again.",
                    >= 500 => "Verification service is having issues. Please try again.",
                    _ => "Verification failed. Please try again."
                };
                throw new DojahException(res.StatusCode, dojahErr, userMessage);
            }
            return JsonSerializer.Deserialize<DojahEnvelope<T>>(raw, JsonOpts)!;
        }
    }

}

