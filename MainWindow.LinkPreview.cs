using System.Net.Http;
using System.Text.Json;

namespace YoutubeOrBilibiliMP3Converter;

/// <summary>
/// Link preview: read the metadata of every pasted link so the user can see
/// which link is which — with its cover image when the source provides one —
/// before starting a download.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>Preview metadata for one pasted link.</summary>
    private sealed record LinkPreviewEntry(
        string Url,
        string Kind,
        string? Title,
        string? ThumbnailUrl,
        double? DurationSeconds,
        int? ItemCount,
        string? Error);

    /// <summary>
    /// Read the metadata of every link one by one. One link at a time keeps the
    /// browser cookie fallback and the shared parse state predictable.
    /// </summary>
    private async Task<List<LinkPreviewEntry>> BuildLinkPreviewsAsync(
        IReadOnlyList<string> urls,
        Action<int, int>? onProgress,
        CancellationToken token)
    {
        var ytDlpPath = ToolLocator.FindExecutable("yt-dlp");
        var entries = new List<LinkPreviewEntry>(urls.Count);
        if (ytDlpPath is null)
        {
            foreach (var url in urls)
            {
                entries.Add(new LinkPreviewEntry(url, "video", null, null, null, null,
                    "找不到 yt-dlp，無法預覽連結。請先安裝配套工具。"));
            }

            return entries;
        }

        for (var index = 0; index < urls.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            onProgress?.Invoke(index + 1, urls.Count);
            entries.Add(await BuildLinkPreviewAsync(ytDlpPath, urls[index], token).ConfigureAwait(false));
        }

        return entries;
    }

    private async Task<LinkPreviewEntry> BuildLinkPreviewAsync(
        string ytDlpPath,
        string url,
        CancellationToken token)
    {
        try
        {
            if (PlaylistSource.Parse(url) is { } playlist)
            {
                return await BuildPlaylistPreviewAsync(ytDlpPath, playlist, url, token).ConfigureAwait(false);
            }

            if (IsYouTubeChannelUrl(url))
            {
                var channel = await DumpChannelInfoAsync(ytDlpPath, url, token, captureFormatChoices: false)
                    .ConfigureAwait(false);
                return channel is null
                    ? new LinkPreviewEntry(url, "channel", null, null, null, null, "無法讀取這個頻道。")
                    : new LinkPreviewEntry(url, "channel", channel.Title, channel.ThumbnailUrl, null, null, null);
            }

            var (info, error) = await DumpPreviewInfoAsync(ytDlpPath, url, token).ConfigureAwait(false);
            return info is null
                ? new LinkPreviewEntry(url, "video", null, null, null, null, error ?? "無法讀取這個連結。")
                : new LinkPreviewEntry(url, "video", info.Title, info.ThumbnailUrl, info.DurationSeconds, null, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new LinkPreviewEntry(url, "video", null, null, null, null, ex.Message);
        }
    }

    /// <summary>Read one video's metadata without touching the format list.</summary>
    private async Task<(ParsedVideoInfo? Info, string? Error)> DumpPreviewInfoAsync(
        string ytDlpPath,
        string url,
        CancellationToken token)
    {
        var startInfo = ToolProcess.Create(ytDlpPath);
        startInfo.Environment["PYTHONIOENCODING"] = "utf-8";
        startInfo.Environment["PYTHONUTF8"] = "1";
        startInfo.ArgumentList.Add("--dump-single-json");
        startInfo.ArgumentList.Add("--no-playlist");
        startInfo.ArgumentList.Add("--skip-download");
        startInfo.ArgumentList.Add("--encoding");
        startInfo.ArgumentList.Add("utf-8");
        AddYoutubeCompatibilityArguments(startInfo, url, fallback: false);
        AddBilibiliBrowserHeaders(startInfo, url);
        var cookieSelection = AddCookieArguments(startInfo, url);
        startInfo.ArgumentList.Add(NormalizeMediaUrl(url));

        var (exitCode, stdout, stderr) = await ToolProcess.RunAsync(startInfo, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();

        if (exitCode != 0)
        {
            var detail = ClassifyParseFailure(stderr, url, cookieSelection, _automaticBrowserCookiesUnavailable);
            return (null, detail);
        }

        try
        {
            using var doc = JsonDocument.Parse(stdout);
            var (info, _) = ReadVideoInfoPayload(doc.RootElement, url);
            return (info, null);
        }
        catch (Exception ex)
        {
            return (null, $"無法讀取影片資訊：{ex.Message}");
        }
    }

    private async Task<LinkPreviewEntry> BuildPlaylistPreviewAsync(
        string ytDlpPath,
        PlaylistSource source,
        string url,
        CancellationToken token)
    {
        if (source.Mid is not null)
        {
            try
            {
                using var client = new HttpClient();
                var group = await PlaylistReader.ReadBilibiliAsync(source, client, token).ConfigureAwait(false);
                return new LinkPreviewEntry(url, "playlist", group.Title, null, null, group.Items.Count, null);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new LinkPreviewEntry(url, "playlist", null, null, null, null,
                    $"無法讀取這個清單：{ex.Message}");
            }
        }

        var startInfo = ToolProcess.Create(ytDlpPath, "--ignore-config", "--flat-playlist", "--yes-playlist",
            "--dump-single-json", "--skip-download", "--encoding", "utf-8");
        if (!string.IsNullOrEmpty(_cookiesFilePath) && File.Exists(_cookiesFilePath))
        {
            startInfo.ArgumentList.Add("--cookies");
            startInfo.ArgumentList.Add(_cookiesFilePath);
        }

        startInfo.ArgumentList.Add(source.Url);
        var (exitCode, stdout, stderr) = await ToolProcess.RunAsync(startInfo, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();

        if (exitCode != 0)
        {
            return new LinkPreviewEntry(url, "playlist", null, null, null, null,
                ClassifyParseFailure(stderr, url, null, _automaticBrowserCookiesUnavailable));
        }

        try
        {
            using var doc = JsonDocument.Parse(stdout);
            var root = doc.RootElement;
            var title = root.TryGetProperty("title", out var titleElement) ? titleElement.GetString() : null;
            var thumbnail = ExtractThumbnailUrl(root);
            var count = root.TryGetProperty("entries", out var entries)
                && entries.ValueKind == JsonValueKind.Array
                ? entries.GetArrayLength()
                : (int?)null;
            return new LinkPreviewEntry(url, "playlist", title ?? "YouTube 播放清單", thumbnail, null, count, null);
        }
        catch (Exception ex)
        {
            return new LinkPreviewEntry(url, "playlist", null, null, null, null,
                $"無法讀取清單資訊：{ex.Message}");
        }
    }
}
