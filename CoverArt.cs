using System.Text.Json;
using System.Text.RegularExpressions;

namespace YoutubeOrBilibiliMP3Converter;

internal sealed record CoverArt(string? ThumbnailUrl, string? OutputPath, string? FailureUrl = null)
{
    public static string? WebUrl(string? value)
    {
        var url = value?.Trim();
        if (url?.StartsWith("//", StringComparison.Ordinal) == true)
            url = "https:" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")
            || uri.Host.Length == 0 || uri.UserInfo.Length != 0)
            return null;
        return uri.Scheme == "http" && uri.Host.EndsWith(".hdslb.com", StringComparison.OrdinalIgnoreCase)
            ? "https:" + url![5..] : url;
    }

    public static string? YouTubeCover(string? source)
    {
        if (!YoutubeDownloadPolicy.IsYouTubeUrl(source) || WebUrl(source) == null)
            return null;
        var uri = new Uri(source!);
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var id = uri.Host == "youtu.be" ? parts.FirstOrDefault()
            : parts is ["shorts" or "embed" or "live", var video] ? video
            : System.Web.HttpUtility.ParseQueryString(uri.Query)["v"];
        return id != null && Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{11}\z")
            ? $"https://i.ytimg.com/vi/{id}/hqdefault.jpg" : null;
    }

    // Older history entries stored only the local path. Read the source tag written
    // by yt-dlp, never infer the relationship from ordering or similar filenames.
    public async Task<byte[]?> ReadAsync(CancellationToken token)
    {
        var url = WebUrl(ThumbnailUrl) ?? YouTubeCover(FailureUrl);
        if (url == null && OutputPath is { } path && File.Exists(path)
            && ToolLocator.FindExecutable("ffprobe") is { } probe)
        {
            var start = ToolProcess.Create(probe, "-v", "error", "-protocol_whitelist", "file",
                "-select_streams", "v", "-show_entries", "stream=index:stream_disposition=attached_pic:format_tags=purl,comment",
                "-of", "json", path);
            var (code, output, _) = await ToolProcess.RunAsync(start, token).ConfigureAwait(false);
            if (code != 0)
                return null;
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            if (root.TryGetProperty("streams", out var streams))
            {
                foreach (var stream in streams.EnumerateArray())
                {
                    if (stream.TryGetProperty("disposition", out var flags)
                        && flags.TryGetProperty("attached_pic", out var pic) && pic.GetInt32() == 1
                        && ToolLocator.FindExecutable("ffmpeg") is { } ffmpeg)
                    {
                        var bytes = await ReadEmbeddedAsync(ffmpeg, path, stream.GetProperty("index").GetInt32(), token)
                            .ConfigureAwait(false);
                        if (bytes != null) return bytes;
                    }
                }
            }
            if (root.TryGetProperty("format", out var format) && format.TryGetProperty("tags", out var tags))
            {
                foreach (var tag in tags.EnumerateObject())
                {
                    if (tag.Name.ToLowerInvariant() is not ("purl" or "comment")) continue;
                    url = YouTubeCover(tag.Value.GetString());
                    if (url != null) break;
                }
            }
        }
        if (url == null) return null;
        var referer = new Uri(url).Host.EndsWith(".hdslb.com", StringComparison.OrdinalIgnoreCase)
            ? "https://www.bilibili.com/" : null;
        return await AppHttp.GetBytesAsync(url, referer, token).ConfigureAwait(false);
    }

    private static async Task<byte[]?> ReadEmbeddedAsync(string ffmpeg, string path, int index, CancellationToken token)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"converter-cover-{Guid.NewGuid():N}.png");
        try
        {
            var start = ToolProcess.Create(ffmpeg, "-nostdin", "-v", "error", "-protocol_whitelist", "file",
                "-i", path, "-map", $"0:{index}", "-frames:v", "1", "-vf", "scale=256:256:force_original_aspect_ratio=decrease",
                "-update", "1", temp);
            var (code, _, _) = await ToolProcess.RunAsync(start, token).ConfigureAwait(false);
            return code == 0 && File.Exists(temp) ? await File.ReadAllBytesAsync(temp, token).ConfigureAwait(false) : null;
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
