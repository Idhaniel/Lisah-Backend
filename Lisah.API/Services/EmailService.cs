using Lisah.API.Interfaces;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Lisah.API.Services
{
    /// <summary>
    /// Email sending with selectable transport, because hosts like Render BLOCK outbound SMTP
    /// ports (25/465/587) — MailKit itself was never the problem; the network path was. The fix is
    /// to deliver over HTTPS (port 443, always open) via an email API.
    ///
    /// Config: EmailProviderSettings:Provider = "brevo" | "resend" | "smtp"
    ///  - brevo  : POST https://api.brevo.com/v3/smtp/email   (free tier ~300/day; header "api-key")
    ///  - resend : POST https://api.resend.com/emails          (free tier ~100/day; Bearer key)
    ///  - smtp   : the original MailKit path — fine locally, dead on Render.
    /// ApiKey comes from EMAIL_API_KEY env var or EmailProviderSettings:ApiKey.
    /// From address/name reuse your existing FROM_EMAIL / FromAddress settings.
    /// </summary>
    public class EmailService : IEmailService
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
        private readonly IConfiguration config;
        private readonly ILogger<EmailService> _logger;

        public EmailService(IConfiguration config, ILogger<EmailService> logger)
        {
            this.config = config;
            _logger = logger;
        }

        public async Task SendAsync(string to, string subject, string body)
        {
            var provider = (Environment.GetEnvironmentVariable("EMAIL_PROVIDER")
                            ?? config["EmailProviderSettings:Provider"]
                            ?? "smtp").Trim().ToLowerInvariant();

            switch (provider)
            {
                case "brevo":
                    await SendViaBrevoAsync(to, subject, body);
                    break;
                case "mailtrap":
                    await SendViaMailtrapAsync(to, subject, body);
                    break;
                case "resend":
                    await SendViaResendAsync(to, subject, body);
                    break;
                default:
                    await SendViaSmtpAsync(to, subject, body);
                    break;
            }
        }

        // ---------------- HTTPS transports (work everywhere, including Render) ----------------

        private async Task SendViaBrevoAsync(string to, string subject, string body)
        {
            var payload = new
            {
                sender = new { email = FromAddress(), name = FromName() },
                to = new[] { new { email = to } },
                subject,
                htmlContent = body
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email")
            {
                Content = JsonContent(payload)
            };
            req.Headers.Add("api-key", ApiKey());

            using var res = await Http.SendAsync(req);
            await EnsureSentAsync(res, "Brevo", to);
        }

        private async Task SendViaResendAsync(string to, string subject, string body)
        {
            var payload = new
            {
                from = string.IsNullOrEmpty(FromName()) ? FromAddress() : $"{FromName()} <{FromAddress()}>",
                to = new[] { to },
                subject,
                html = body
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
            {
                Content = JsonContent(payload)
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey());

            using var res = await Http.SendAsync(req);
            await EnsureSentAsync(res, "Resend", to);
        }

        private async Task EnsureSentAsync(HttpResponseMessage res, string provider, string to)
        {
            if (res.IsSuccessStatusCode)
            {
                _logger.LogInformation("{Provider} accepted email to {To}.", provider, to);
                return;
            }

            var raw = await res.Content.ReadAsStringAsync();
            _logger.LogError("{Provider} rejected email to {To}: {Status} {Body}", provider, to, (int)res.StatusCode, Truncate(raw, 500));
            throw new InvalidOperationException($"{provider} rejected the email ({(int)res.StatusCode}).");
        }

        private async Task SendViaMailtrapAsync(string to, string subject, string body)
        {
            var payload = new
            {
                from = new { email = FromAddress(), name = FromName() },
                to = new[] { new { email = to } },
                subject,
                text = body
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://sandbox.api.mailtrap.io/api/send/3931861")
            {
                Content = JsonContent(payload)
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey());

            using var res = await Http.SendAsync(req);
            await EnsureSentAsync(res, "Mailtrap", to);
        }

        // ---------------- original SMTP transport (local dev / non-blocking hosts) ----------------

        private async Task SendViaSmtpAsync(string to, string subject, string body)
        {
            var email = new MimeMessage();
            email.From.Add(MailboxAddress.Parse(FromAddress()));
            email.To.Add(MailboxAddress.Parse(to));
            email.Subject = subject;
            email.Body = new TextPart(MimeKit.Text.TextFormat.Html) { Text = body };

            using var smtp = new SmtpClient() { Timeout = 15000 };
            var host = Environment.GetEnvironmentVariable("EMAIL_HOST") ?? config["EmailProviderSettings:Host"];
            var port = int.Parse(Environment.GetEnvironmentVariable("EMAIL_PORT") ?? config["EmailProviderSettings:Port"] ?? "587");
            var user = Environment.GetEnvironmentVariable("EMAIL_USER") ?? config["EmailProviderSettings:Username"];
            var password = Environment.GetEnvironmentVariable("EMAIL_PASS") ?? config["EmailProviderSettings:Password"];

            await smtp.ConnectAsync(host, port, SecureSocketOptions.StartTls);
            await smtp.AuthenticateAsync(user, password);
            await smtp.SendAsync(email);
            await smtp.DisconnectAsync(true);
        }

        // ---------------- helpers ----------------

        private string FromAddress()
        {
            return Environment.GetEnvironmentVariable("FROM_EMAIL") ?? config["EmailProviderSettings:FromAddress"] ?? "";
        }

        private string FromName()
        {
            return Environment.GetEnvironmentVariable("FROM_NAME") ?? config["EmailProviderSettings:FromName"] ?? "Lisah";
        }

        private string ApiKey()
        {
            return Environment.GetEnvironmentVariable("EMAIL_API_KEY") ?? config["EmailProviderSettings:ApiKey"] ?? "";
        }

        private static StringContent JsonContent(object payload)
        {
            return new(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json");
        }

        private static string Truncate(string s, int max)
        {
            return s.Length <= max ? s : s[..max];
        }
    }
}
