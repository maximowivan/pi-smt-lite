using System.Text;
using System.Text.RegularExpressions;

namespace PiSmtLite.Core.Services;

/// <summary>Wildcard matching (* and ?) for point names, plus parsing of simple PI queries.</summary>
public static class GlobMatcher
{
    private static readonly Dictionary<string, Regex> RegexCache = new(StringComparer.Ordinal);

    public static bool ContainsWildcard(string text) => text.IndexOfAny(new[] { '*', '?' }) >= 0;

    public static bool IsMatch(string text, string pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return true;
        }

        Regex regex;
        lock (RegexCache)
        {
            if (!RegexCache.TryGetValue(pattern, out regex!))
            {
                regex = new Regex("^" + WildcardToRegex(pattern) + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
                if (RegexCache.Count > 512)
                {
                    RegexCache.Clear();
                }

                RegexCache[pattern] = regex;
            }
        }

        return regex.IsMatch(text);
    }

    private static string WildcardToRegex(string pattern)
    {
        var builder = new StringBuilder(pattern.Length * 2);
        foreach (var ch in pattern)
        {
            builder.Append(ch switch
            {
                '*' => ".*",
                '?' => ".",
                _ => Regex.Escape(ch.ToString()),
            });
        }

        return builder.ToString();
    }

    /// <summary>
    /// Accepts either a plain substring, a wildcard mask, or a PI style "name:=mask" query.
    /// Returns the effective mask and whether descriptor should be searched too.
    /// </summary>
    public static (string Mask, bool SearchDescriptor) Normalize(string text)
    {
        var trimmed = text.Trim();
        foreach (var prefix in new[] { "name:=", "tag:=", "descriptor:=" })
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return (trimmed[prefix.Length..].Trim(), prefix.StartsWith("descriptor", StringComparison.OrdinalIgnoreCase));
            }
        }

        return (trimmed, true);
    }
}
