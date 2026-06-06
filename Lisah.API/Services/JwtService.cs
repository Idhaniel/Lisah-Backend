using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using Lisah.API.Utilities;
using Lisah.API.Dtos;
using Lisah.API.Entities;

namespace Lisah.API.Services
{
    public class JwtService(IConfiguration configuration)
    {
        public (string AccessToken, RefreshTokenEntity RefreshToken) GenerateTokens(CreateTokenForUserDto userInfo, string? createdByIp)
        {
            RefreshTokenEntity refreshToken = new()
            {
                Token = TokenGenerator.GenerateSecureToken(),
                UserId = userInfo.Id,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddDays(7),
                CreatedByIp = createdByIp
            };

            string issuer = Environment.GetEnvironmentVariable("JWT_ISSUER")
                            ?? configuration["JWT-Config:Issuer"];

            string audience = Environment.GetEnvironmentVariable("JWT_AUDIENCE")
                              ?? configuration["JWT-Config:Audience"];

            string key = Environment.GetEnvironmentVariable("JWT_KEY")
                         ?? configuration["JWT-Config:Key"];

            int lifetime = int.Parse(Environment.GetEnvironmentVariable("JWT_LIFETIME")
                            ?? configuration["JWT-Config:LifetimeInMinutes"]
                            ?? "60");

            var now = DateTimeOffset.UtcNow;
            // var expires = now.AddMinutes(configuration.GetValue<int>("JWT-Config:LifetimeInMinutes"));
            var expires = now.AddMinutes(lifetime);

            SecurityTokenDescriptor tokenDescriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, userInfo.Id.ToString()),
                    new Claim(ClaimTypes.Email, userInfo.Email),
                    new Claim("is_kyc", userInfo.IsKycVerified.ToString().ToLower())
                }),
                NotBefore = now.UtcDateTime,
                IssuedAt = now.UtcDateTime,
                Issuer = issuer,
                Audience = audience,
                Expires = expires.UtcDateTime,
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256Signature)
            };

            JwtSecurityTokenHandler tokenHandler = new JwtSecurityTokenHandler();
            SecurityToken securityToken = tokenHandler.CreateToken(tokenDescriptor);

            return (tokenHandler.WriteToken(securityToken), refreshToken);
        }

        public string RenewAccessToken(CreateTokenForUserDto userInfo)
        {
            string issuer = Environment.GetEnvironmentVariable("JWT_ISSUER")
                            ?? configuration["JWT-Config:Issuer"];

            string audience = Environment.GetEnvironmentVariable("JWT_AUDIENCE")
                              ?? configuration["JWT-Config:Audience"];

            string key = Environment.GetEnvironmentVariable("JWT_KEY")
                         ?? configuration["JWT-Config:Key"];

            int lifetime = int.Parse(Environment.GetEnvironmentVariable("JWT_LIFETIME")
                            ?? configuration["JWT-Config:LifetimeInMinutes"]
                            ?? "60");

            var now = DateTimeOffset.UtcNow;
            var expires = now.AddMinutes(lifetime);
            SecurityTokenDescriptor tokenDescriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, userInfo.Id.ToString()),
                    new Claim(ClaimTypes.Email, userInfo.Email),
                    new Claim("is_kyc", userInfo.IsKycVerified.ToString().ToLower())
                }),
                NotBefore = now.UtcDateTime,
                IssuedAt = now.UtcDateTime,
                Issuer = issuer,
                Audience = audience,
                Expires = expires.UtcDateTime,
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256Signature)
            };

            JwtSecurityTokenHandler tokenHandler = new JwtSecurityTokenHandler();
            SecurityToken securityToken = tokenHandler.CreateToken(tokenDescriptor);
            return tokenHandler.WriteToken(securityToken);
        }

    }
}
