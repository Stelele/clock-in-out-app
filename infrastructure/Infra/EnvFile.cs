using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Renders the droplet's <c>.env</c>: single-quoted so compose never interpolates <c>$</c>. Compose's
/// dotenv parser (not POSIX sh) reads <c>\'</c> inside single quotes as a literal quote, and has no
/// way to write a value that ends in <c>\</c> or already holds <c>\'</c>, so those are rejected.
/// </summary>
public static partial class EnvFile
{
    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex KeyPattern();

    public static string Render(IReadOnlyList<KeyValuePair<string, string>> entries)
    {
        var env = new StringBuilder();
        foreach (var (key, value) in entries)
        {
            if (!KeyPattern().IsMatch(key))
                throw new ArgumentException($"'{key}' is not a valid environment variable name.", nameof(entries));
            // Never echo the value: it is usually a secret.
            if (value.Contains('\n') || value.Contains('\r'))
                throw new ArgumentException($"The value for {key} contains a line break.", nameof(entries));
            if (value.EndsWith('\\') || value.Contains(@"\'"))
                throw new ArgumentException($"The value for {key} ends in a backslash or holds \\', which compose can't quote.", nameof(entries));
            env.Append(key).Append("='").Append(value.Replace("'", @"\'")).Append("'\n");
        }
        return env.ToString();
    }
}
