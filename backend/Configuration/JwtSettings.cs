namespace Grab.Api.Configuration;
public class JwtSettings
{
    public string Issuer { get; set; } = "GrabPlatform";
    public string Audience { get; set; } = "GrabFrontend";
    public string SigningKey { get; set; } = "";
    public int ExpiryMinutes { get; set; } = 30;
    /// <summary>A sign-in stays renewable this long after its last use.</summary>
    public int RefreshDays { get; set; } = 14;
    /// <summary>Hard limit for one sign-in, however often it is renewed.</summary>
    public int RefreshMaxDays { get; set; } = 30;
}
