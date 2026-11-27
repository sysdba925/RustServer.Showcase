using System.Text;
using System.Text.RegularExpressions;

namespace RustServer.Plugins.Features.PluginManagement.Runtime;

// Reads on-disk Oxide [Info(name, author, version)] metadata; never executes the script.
internal static class OxideInfoVersionReader
{
    private const int MaximumScriptBytes = 2 * 1024 * 1024;

    private static readonly Regex InfoAttribute = new(
        """\[\s*(?:(?:Oxide\.Plugins\.)?Info(?:Attribute)?)\s*\(\s*"(?:\\.|[^"\\])*"\s*,\s*"(?:\\.|[^"\\])*"\s*,\s*"(?<version>(?:\\.|[^"\\])*)"\s*\)\s*\]""",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(150));

    public static async Task<string?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
            8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (input.Length > MaximumScriptBytes) return null;

        using var reader = new StreamReader(input, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        var text = await reader.ReadToEndAsync(cancellationToken);
        try
        {
            var clean = RemoveComments(text);
            var match = InfoAttribute.Match(clean);
            if (!match.Success) return null;
            // Only an unambiguous, literal version in the Info attribute is supported.
            if (InfoAttribute.Matches(clean).Count != 1) return null;
            var version = Regex.Unescape(match.Groups["version"].Value);
            return version.Length is > 0 and <= 100 && !string.IsNullOrWhiteSpace(version)
                ? version : null;
        }
        catch (Exception exception) when (exception is RegexMatchTimeoutException or ArgumentException)
        {
            return null;
        }
    }

    // Preserve strings verbatim while removing line and block comments.
    private static string RemoveComments(string text)
    {
        var output = new StringBuilder(text.Length);
        var state = 0; // code, line comment, block comment, string, character, verbatim string
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (state == 0)
            {
                if (c == '/' && next == '/') { state = 1; output.Append("  "); i++; continue; }
                if (c == '/' && next == '*') { state = 2; output.Append("  "); i++; continue; }
                if (c == '@' && next == '"') { state = 5; output.Append("@\""); i++; continue; }
                if (c == '"') state = 3;
                else if (c == '\'') state = 4;
                output.Append(c);
            }
            else if (state == 1)
            {
                if (c == '\n') { state = 0; output.Append(c); }
                else output.Append(' ');
            }
            else if (state == 2)
            {
                if (c == '*' && next == '/') { state = 0; output.Append("  "); i++; }
                else output.Append(c == '\n' ? '\n' : ' ');
            }
            else if (state == 5)
            {
                output.Append(c);
                if (c == '"' && next == '"') { output.Append(next); i++; }
                else if (c == '"') state = 0;
            }
            else
            {
                output.Append(c);
                if (c == '\\' && next != '\0') { output.Append(next); i++; }
                else if ((state == 3 && c == '"') || (state == 4 && c == '\'')) state = 0;
            }
        }

        return output.ToString();
    }
}
