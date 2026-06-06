using MailKit.Security;
using MailKit.Net.Smtp;
using MimeKit;
using Lisah.API.Interfaces;

namespace Lisah.API.Services
{
    public class EmailService : IEmailService
    {
        private readonly IConfiguration config;

        public EmailService(IConfiguration config)
        {
            this.config = config;
        }

        public async Task SendAsync(string to, string subject, string body)
        {
            var email = new MimeMessage();
            email.From.Add(MailboxAddress.Parse(Environment.GetEnvironmentVariable("FROM_EMAIL") ?? config["EmailProviderSettings:FromAddress"]));
            email.To.Add(MailboxAddress.Parse(to));
            email.Subject = subject;
            email.Body = new TextPart(MimeKit.Text.TextFormat.Html) { Text = body };

            using var smtp = new SmtpClient() { Timeout = 15000 };
            //await smtp.ConnectAsync(config["Email:SmtpHost"], int.Parse(config["Email:SmtpPort"]), true);
            var host = Environment.GetEnvironmentVariable("EMAIL_HOST") ?? config["EmailProviderSettings:Host"];
            var port = int.Parse(Environment.GetEnvironmentVariable("EMAIL_PORT") ?? config["EmailProviderSettings:Port"]);
            var user = Environment.GetEnvironmentVariable("EMAIL_USER") ?? config["EmailProviderSettings:Username"];
            var password = Environment.GetEnvironmentVariable("EMAIL_PASS") ?? config["EmailProviderSettings:Password"];

            await smtp.ConnectAsync(host, port, SecureSocketOptions.StartTls);
            await smtp.AuthenticateAsync(user, password);
            await smtp.SendAsync(email);
            await smtp.DisconnectAsync(true);
        }
    }
}
