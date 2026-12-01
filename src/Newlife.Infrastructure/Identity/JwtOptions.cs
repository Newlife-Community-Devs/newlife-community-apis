namespace Newlife.Infrastructure.Identity;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "newlife-community-apis";

    public string Audience { get; set; } = "newlife-website";

    public string SigningKey { get; set; } = string.Empty;

    // Short-lived on purpose: refresh rotation already handles renewal, and
    // a shorter window bounds the damage of a leaked or stale-role token.
    public int AccessTokenMinutes { get; set; } = 15;

    public int RefreshTokenDays { get; set; } = 30;

    public int RefreshRotationGraceSeconds { get; set; } = 60;
}
