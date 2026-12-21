using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace GeminiTaskbar.Services;

public sealed record WebPageFetchResult(
    bool Success,
    string? Title,
    string? PlainText,
    string? ErrorMessage);

public sealed class WebPageContentFetcher
{
    private const int MaxResponseBytes = 256 * 1024;
    private const int MaxPlainTextLength = 12_000;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

    private static readonly HttpClient SharedClient = CreateHttpClient();

    private static readonly Regex TitleRegex = new(
        @"<title\b[^>]*>(.*?)</title>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex HtmlCommentRegex = new(
        @"<!--[\s\S]*?-->",
        RegexOptions.Compiled);

    private static readonly Regex IgnoredBlocksRegex = new(
        @"<(script|style|noscript|svg)\b[^>]*>.*?</\1>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex HtmlTagRegex = new(
        @"<[^>]+>",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex WhitespaceRegex = new(
        @"\s+",
        RegexOptions.Compiled);

    public static async Task<WebPageFetchResult> FetchReadableTextAsync(
        string url,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return new WebPageFetchResult(false, null, null, "Geçersiz HTTP/HTTPS bağlantısı.");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using HttpResponseMessage response = await SharedClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return new WebPageFetchResult(
                    false,
                    null,
                    null,
                    $"Sayfa yüklenemedi (HTTP {(int)response.StatusCode}).");
            }

            string rawHtml = await ReadLimitedTextAsync(response.Content, cancellationToken)
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(rawHtml))
            {
                return new WebPageFetchResult(false, null, null, "Sayfa içeriği boş.");
            }

            string? title = ExtractTitle(rawHtml);
            string plainText = ExtractPlainText(rawHtml);

            if (string.IsNullOrWhiteSpace(plainText))
            {
                return new WebPageFetchResult(false, title, null, "Okunabilir metin bulunamadı.");
            }

            return new WebPageFetchResult(true, title, plainText, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new WebPageFetchResult(false, null, null, "İstek zaman aşımına uğradı.");
        }
        catch (OperationCanceledException)
        {
            return new WebPageFetchResult(false, null, null, "İstek iptal edildi.");
        }
        catch (HttpRequestException ex)
        {
            return new WebPageFetchResult(false, null, null, $"Bağlantı hatası: {ex.Message}");
        }
        catch (Exception ex)
        {
            return new WebPageFetchResult(false, null, null, $"İçerik okunamadı: {ex.Message}");
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = RequestTimeout
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
        return client;
    }

    private static async Task<string> ReadLimitedTextAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        byte[] buffer = new byte[8192];
        int totalRead = 0;

        while (totalRead < MaxResponseBytes)
        {
            int toRead = Math.Min(buffer.Length, MaxResponseBytes - totalRead);
            int read = await stream.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            memory.Write(buffer, 0, read);
            totalRead += read;
        }

        Encoding encoding = ResolveEncoding(content.Headers.ContentType?.CharSet);
        return encoding.GetString(memory.GetBuffer(), 0, (int)memory.Length);
    }

    private static Encoding ResolveEncoding(string? charSet)
    {
        if (!string.IsNullOrWhiteSpace(charSet))
        {
            try
            {
                return Encoding.GetEncoding(charSet.Trim('"', '\'', ' '));
            }
            catch (ArgumentException)
            {
                // Fall back to UTF-8 for unknown charsets.
            }
        }

        return Encoding.UTF8;
    }

    private static string? ExtractTitle(string html)
    {
        Match match = TitleRegex.Match(html);
        if (!match.Success)
        {
            return null;
        }

        string decoded = WebUtility.HtmlDecode(match.Groups[1].Value);
        string collapsed = WhitespaceRegex.Replace(decoded, " ").Trim();
        return string.IsNullOrEmpty(collapsed) ? null : collapsed;
    }

    private static string ExtractPlainText(string html)
    {
        string withoutComments = HtmlCommentRegex.Replace(html, " ");
        string stripped = IgnoredBlocksRegex.Replace(withoutComments, " ");
        stripped = HtmlTagRegex.Replace(stripped, " ");
        string decoded = WebUtility.HtmlDecode(stripped);
        string collapsed = WhitespaceRegex.Replace(decoded, " ").Trim();

        if (collapsed.Length > MaxPlainTextLength)
        {
            return collapsed[..MaxPlainTextLength];
        }

        return collapsed;
    }
}
