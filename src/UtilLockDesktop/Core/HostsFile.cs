using System.Text;

namespace UtilLock.Desktop.Core;

/// <summary>Pure text transforms of the hosts file. Only the marked block is ever added or removed.</summary>
public static class HostsFile
{
    public const string Begin = "# >>> UtilLockDesktop (no editar este bloque)";
    public const string End = "# <<< UtilLockDesktop";

    private static readonly string[] Prefixes = ["", "www.", "m."];

    public static bool HasBlock(string content) => content.Contains(Begin, StringComparison.Ordinal);

    public static string Remove(string content)
    {
        var start = content.IndexOf(Begin, StringComparison.Ordinal);
        if (start < 0) return content;
        var end = content.IndexOf(End, start, StringComparison.Ordinal);
        // A block without its closing marker was edited by hand: do not guess where it stops.
        if (end < 0) throw new InvalidDataException("El bloque de UtilLock en hosts no tiene línea de cierre. Revísalo a mano.");
        end += End.Length;
        if (end < content.Length && content[end] == '\r') end++;
        if (end < content.Length && content[end] == '\n') end++;
        return content.Remove(start, end - start);
    }

    public static string Apply(string content, IEnumerable<string> domains)
    {
        var clean = Remove(content);
        var list = domains.ToList();
        if (list.Count == 0) return clean;

        var builder = new StringBuilder(clean);
        if (clean.Length > 0 && !clean.EndsWith('\n')) builder.Append("\r\n");
        builder.Append(Begin).Append("\r\n");
        foreach (var domain in list)
        {
            // Callers pass normalized names; refuse anything that could inject extra lines.
            if (Matcher.NormalizeDomain(domain) != domain)
                throw new ArgumentException($"Dominio no válido: {domain}", nameof(domains));
            foreach (var prefix in Prefixes)
            {
                builder.Append("0.0.0.0 ").Append(prefix).Append(domain).Append("\r\n");
                builder.Append(":: ").Append(prefix).Append(domain).Append("\r\n");
            }
        }
        builder.Append(End).Append("\r\n");
        return builder.ToString();
    }
}
