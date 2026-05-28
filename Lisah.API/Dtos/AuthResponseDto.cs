namespace Lisah.API.Dtos
{
    /// <summary>
    /// Response returned when user successfully signs in.
    /// Contains access token and basic user details.
    /// </summary>
    public class AuthResponseDto
    {
        /// <summary>JWT access token. Send as <c>Authorization: Bearer &lt;token&gt;</c> on subsequent requests.</summary>
        public string Token { get; set; }

        /// <summary>Public information about the authenticated user.</summary>
        public UserInfoDto User { get; set; }
    }

    /// <summary>
    /// Public identity details for a user. Returned in the sign-in response.
    /// </summary>
    /// <param name="Id">Unique identifier for the user.</param>
    /// <param name="Username">User's chosen display name.</param>
    /// <param name="Email">User's verified email address.</param>
    /// <param name="IsKycVerified">Whether the user has completed KYC. If false, the frontend should route to the KYC screen before allowing app access.</param>
    public record UserInfoDto(int Id, string Username, string Email, bool IsKycVerified);
}
