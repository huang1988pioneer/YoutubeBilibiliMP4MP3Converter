namespace YoutubeOrBilibiliMP3Converter;

internal sealed record DownloadFailure(string Number, string? Title, string Url, string Format,
    string Reason, bool OfferUpdate = false)
{
    public Uri? SourceUri => Uri.TryCreate(Url, UriKind.Absolute, out var uri)
        && uri.Scheme is "https" or "http" && !string.IsNullOrEmpty(uri.Host) ? uri : null;

    public string Heading => $"{Number} · {Format}" +
        (string.IsNullOrWhiteSpace(Title) || Title == Url ? "" : $"　{Title}");
}

// stdout and stderr are read concurrently. Keep diagnostics scoped to one attempt,
// independent of UI log truncation and earlier videos or retries.
internal sealed class DownloadAttempt(string? previousTitle = null)
{
    public const string TitlePrefix = "CONVERTER_TITLE:";
    public const string ThumbnailPrefix = "CONVERTER_THUMBNAIL:";
    private readonly Queue<string> _lines = new();
    public string? Title { get; private set; } = previousTitle;

    public void Record(string line)
    {
        lock (_lines)
        {
            if (line.StartsWith(TitlePrefix, StringComparison.Ordinal))
            {
                Title = line[TitlePrefix.Length..].Trim();
                return;
            }
            if (_lines.Count == 40)
                _lines.Dequeue();
            _lines.Enqueue(line.Length > 2048 ? line[..2048] : line);
        }
    }

    public string Log
    {
        get { lock (_lines) return string.Join('\n', _lines); }
    }

    public DownloadFailure Failure(string number, string title, string url, string format, int code,
        string? reason = null)
    {
        var log = Log;
        return new(number, string.IsNullOrWhiteSpace(Title) ? title : Title, url, format,
            reason ?? DownloadFailureText.Summarize($"轉換失敗，結束碼 {code}", log),
            reason == null && DownloadFailureText.ShouldOfferYtDlpUpdate(log));
    }
}
