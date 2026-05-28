namespace Lisah.API.Dtos
{
    public record CreateTokenForUserDto(int Id, string Email, bool IsKycVerified);
}
