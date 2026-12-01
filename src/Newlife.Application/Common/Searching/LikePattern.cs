namespace Newlife.Application.Common.Searching;

/// <summary>
/// Builds LIKE patterns from user-supplied search text, escaping SQL LIKE
/// wildcards so a search for "%" or "_" matches literally instead of
/// matching every row.
/// </summary>
public static class LikePattern
{
    public static string FromSearch(string? search)
    {
        var escaped = (search ?? string.Empty)
            .Trim()
            .ToLowerInvariant()
            .Replace("\\", "\\\\")
            .Replace("%", "\\%")
            .Replace("_", "\\_");

        return $"%{escaped}%";
    }

    public const string EscapeCharacter = "\\";
}
