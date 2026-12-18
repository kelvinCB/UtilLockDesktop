using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UtilLock.Desktop.Core;

public sealed record BlockRules(IReadOnlyList<string> Keywords, IReadOnlyList<string> Domains)
{
    public static BlockRules From(AppConfig config)
    {
        var keywords = config.Keywords
            .Select(Matcher.Fold)
            .Where(k => k.Length >= Matcher.MinKeywordLength)
            .Distinct()
            .ToList();

        IEnumerable<string> raw = config.Domains;
        if (config.BlockAdultList) raw = raw.Concat(AdultDomains.All);
        var domains = raw.Select(Matcher.NormalizeDomain).OfType<string>().Distinct().ToList();

        return new BlockRules(keywords, domains);
    }
}

public static partial class Matcher
{
    public const int MinKeywordLength = 2;

    private static readonly string[] InternalSchemes =
        ["chrome:", "edge:", "brave:", "opera:", "vivaldi:", "about:", "chrome-extension:", "devtools:", "moz-extension:"];

    [GeneratedRegex(@"^(?=.{1,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{1,62}$")]
    private static partial Regex DomainRegex();

    /// <summary>Lowercase without accents, so "Pórn" and "porn" are the same word.</summary>
    public static string Fold(string text)
    {
        var decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(c);
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>"https://www.Sitio.com/x?y" becomes "sitio.com"; null when it is not a domain name.</summary>
    public static string? NormalizeDomain(string raw)
    {
        var host = HostOf(raw.Trim().ToLowerInvariant());
        if (host.StartsWith("*.", StringComparison.Ordinal)) host = host[2..];
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        if (host.Any(c => c > 127))
        {
            try { host = new IdnMapping().GetAscii(host); }
            catch (ArgumentException) { return null; }
        }
        return DomainRegex().IsMatch(host) ? host : null;
    }

    private static string HostOf(string address)
    {
        var scheme = address.IndexOf("://", StringComparison.Ordinal);
        // "://" inside a query string is not the scheme of the address.
        if (scheme >= 0 && address.IndexOfAny(['/', '?', '#']) == scheme + 1) address = address[(scheme + 3)..];
        var end = address.IndexOfAny(['/', '?', '#', '\\']);
        if (end >= 0) address = address[..end];
        var at = address.LastIndexOf('@');
        if (at >= 0) address = address[(at + 1)..];
        var colon = address.IndexOf(':');
        if (colon >= 0) address = address[..colon];
        return address.Trim('.');
    }

    /// <summary>Checks what a browser address bar shows. Returns why it is blocked, or null.</summary>
    public static string? CheckAddress(string address, BlockRules rules)
    {
        var text = address.Trim();
        if (text.Length == 0) return null;
        var lower = text.ToLowerInvariant();
        if (InternalSchemes.Any(s => lower.StartsWith(s, StringComparison.Ordinal))) return null;
        if (lower.StartsWith("view-source:", StringComparison.Ordinal)) lower = lower["view-source:".Length..];

        if (!lower.Contains(' '))
        {
            var host = HostOf(lower);
            foreach (var domain in rules.Domains)
                if (host == domain || host.EndsWith("." + domain, StringComparison.Ordinal))
                    return $"sitio «{domain}»";
        }

        var decoded = Fold(Uri.UnescapeDataString(lower.Replace('+', ' ')));
        return MatchKeyword(decoded, rules) ?? MatchKeyword(Fold(lower), rules);
    }

    /// <summary>Fallback for when the address bar cannot be read: keywords in the window title.</summary>
    public static string? CheckTitle(string title, BlockRules rules) => MatchKeyword(Fold(title), rules);

    private static string? MatchKeyword(string haystack, BlockRules rules)
    {
        foreach (var keyword in rules.Keywords)
            if (haystack.Contains(keyword, StringComparison.Ordinal))
                return $"palabra «{keyword}»";
        return null;
    }
}
