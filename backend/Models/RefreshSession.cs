using System.ComponentModel.DataAnnotations;

namespace Grab.Api.Models;

/// <summary>
/// One refresh token in a sign-in "family". Only a SHA-256 digest of the token is stored;
/// the token itself lives in an HttpOnly cookie. Each refresh replaces the token with a new
/// one in the same family. Presenting a replaced token again (outside a short grace window
/// for parallel tabs) revokes the whole family.
/// </summary>
public class RefreshSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid FamilyId { get; set; }
    [MaxLength(64)] public string TokenHash { get; set; } = "";
    /// <summary>The account's security version and role when the family started.</summary>
    public int SecurityVersion { get; set; }
    [MaxLength(16)] public string Role { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>Absolute end of the family, however often it is refreshed.</summary>
    public DateTimeOffset FamilyExpiresAt { get; set; }
    public DateTimeOffset? ReplacedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}
