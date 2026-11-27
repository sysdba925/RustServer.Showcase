using System.Net;
using System.Text.RegularExpressions;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions;

// Diagnostics only; the response body is never retained or interpreted as plugin metadata.
internal static class ExternalVersionResponseDiagnostics
{
    private const int MaxReadCharacters = 1024;
    private const int MaxPreviewCharacters = 256;
    private static readonly Regex HtmlTitle = new(
        @"<title\b[^>]*>(?<title>.*?)</title\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    private static readonly Regex IgnoredHtml = new(
        @"<(script|style|noscript)\b[^>]*>[\s\S]*?</\1\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    private static readonly Regex HtmlTags = new(
        @"<[^>]+>", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private static readonly Regex Whitespace = new(
        @"\s+", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    public static async Task<string> DescribeAsync(
        string provider,
        Uri requestUri,
        HttpResponseMessage response,
        string reason,
        CancellationToken cancellationToken)
    {
        var detail = Describe(provider, requestUri, response, reason);
        if (response.Content is null)
        {
            return detail;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var buffer = new char[MaxReadCharacters + 1];
        var count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
        if (count == 0)
        {
            return detail;
        }

        var excerpt = new string(buffer, 0, count);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        var isHtml = string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "application/xhtml+xml", StringComparison.OrdinalIgnoreCase);

        if (isHtml)
        {
            var match = HtmlTitle.Match(excerpt);
            var title = Clean(WebUtility.HtmlDecode(match.Groups["title"].Value), 120);
            if (title.Length > 0)
            {
                detail += $" Page title: '{title}'.";
            }

            excerpt = HtmlTags.Replace(IgnoredHtml.Replace(excerpt, " "), " ");
        }

        var preview = Clean(WebUtility.HtmlDecode(excerpt), MaxPreviewCharacters);
        if (preview.Length > 0)
        {
            detail += $" Response preview: '{preview}'.";
        }

        return detail;
    }

    public static string Describe(
        string provider,
        Uri requestUri,
        HttpResponseMessage response,
        string reason)
    {
        var status = $"HTTP {(int)response.StatusCode}";
        if (!string.IsNullOrWhiteSpace(response.ReasonPhrase))
        {
            status += " " + response.ReasonPhrase;
        }

        var mediaType = response.Content?.Headers.ContentType?.MediaType ?? "unknown";
        return $"{provider} GET {requestUri.AbsoluteUri} returned {status} (Content-Type: {mediaType}). {reason}";
    }

    public static string DescribeRequest(string provider, Uri requestUri, string reason) =>
        $"{provider} GET {requestUri.AbsoluteUri}: {reason}";

    private static string Clean(string text, int maxCharacters)
    {
        var sanitized = new string(text.Select(character => char.IsControl(character) ? ' ' : character).ToArray());
        sanitized = Whitespace.Replace(sanitized, " ").Trim();
        return sanitized.Length > maxCharacters
            ? sanitized[..maxCharacters] + "..."
            : sanitized;
    }
}
