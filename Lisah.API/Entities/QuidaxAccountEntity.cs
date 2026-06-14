namespace Lisah.API.Entities
{
    /// <summary>
    /// Links a Lisah user to the Quidax sub-account created for them. One row per user.
    /// We keep this separate from UserEntity so the Quidax integration doesn't alter the core user table.
    /// </summary>
    public sealed class QuidaxAccountEntity
    {
        public int Id { get; set; }

        /// <summary>FK to UserEntity.Id.</summary>
        public int UserId { get; set; }

        /// <summary>The Quidax sub-account id (e.g. "fxxwu3kc"). Used as {user_id} in all Quidax calls.</summary>
        public string QuidaxUserId { get; set; } = string.Empty;

        public string? Sn { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
