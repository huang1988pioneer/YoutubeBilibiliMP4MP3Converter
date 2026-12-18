using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace YoutubeOrBilibiliMP3Converter;

internal sealed record PlaylistItem(string Url, string Title, double? Duration = null, int? VideoCount = null,
    string? ThumbnailUrl = null);
internal sealed record PlaylistGroup(string Title, List<PlaylistItem> Items, int Skipped = 0);

internal sealed record PlaylistSource(string Url, string? Mid = null, string? ListId = null, bool Series = false)
{
    public bool IsDirectory => Mid != null && ListId == null;

    // Input URLs have already had optional watch-page list parameters stripped.
    public static PlaylistSource? Parse(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return null;

        if (uri.Host == "space.bilibili.com")
        {
            var match = Regex.Match(uri.AbsolutePath, @"^/([0-9]+)/lists(?:/([0-9]+))?/?$");
            if (!match.Success)
                return null;
            return new(url, match.Groups[1].Value, match.Groups[2].Success ? match.Groups[2].Value : null,
                match.Groups[2].Success && System.Web.HttpUtility.ParseQueryString(uri.Query)["type"] == "series");
        }

        if (!YoutubeDownloadPolicy.IsYouTubeUrl(url))
            return null;

        var list = System.Web.HttpUtility.ParseQueryString(uri.Query)["list"];
        if (string.IsNullOrWhiteSpace(list))
            return null;

        return new($"https://www.youtube.com/playlist?list={Uri.EscapeDataString(list)}");
    }
}

internal static class PlaylistReader
{
    public static ProcessStartInfo YouTubeProbe(string executable, PlaylistSource source, string? cookiesFile)
    {
        var probe = ToolProcess.Create(executable, "--ignore-config", "--flat-playlist", "--yes-playlist",
            "--dump-single-json", "--skip-download", "--encoding", "utf-8");
        if (File.Exists(cookiesFile))
        {
            probe.ArgumentList.Add("--cookies");
            probe.ArgumentList.Add(cookiesFile);
        }
        probe.ArgumentList.Add(source.Url);
        return probe;
    }

    public static PlaylistGroup ParseYouTube(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("entries", out var entries)
            || entries.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("無法讀取 YouTube 播放清單，請確認連結和存取權限。");

        var items = new List<PlaylistItem>();
        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || Text(entry, "id") is not { } id
                || !Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{11}\z"))
                continue;

            var title = Text(entry, "title");
            if (title is "[Private video]" or "[Deleted video]" || Text(entry, "availability") == "private")
                continue;
            items.Add(new($"https://www.youtube.com/watch?v={id}", title ?? id, Duration(entry),
                ThumbnailUrl: YouTubeThumbnail(entry, id)));
        }

        return new(Text(root, "title") ?? "YouTube 播放清單", items, entries.GetArrayLength() - items.Count);
    }

    // A space index contains only preview clips. Fetch the archives of each selected
    // season or series separately, using the page size reported by that endpoint.
    public static async Task<PlaylistGroup> ReadBilibiliAsync(PlaylistSource source, HttpClient client,
        CancellationToken token, string? listName = null)
    {
        var mid = source.Mid;
        var sid = source.ListId;
        var title = listName ?? (source.IsDirectory ? $"Bilibili 空間 · {mid}" : $"Bilibili 系列 · {sid}");
        var items = new List<PlaylistItem>();
        var skipped = 0;
        for (var page = 1; ; page++)
        {
            var path = source.IsDirectory
                ? $"polymer/web-space/seasons_series_list?mid={mid}&page_num={page}&page_size=20"
                : source.Series
                    ? $"series/archives?mid={mid}&series_id={sid}&pn={page}&ps=30"
                    : $"polymer/web-space/seasons_archives_list?mid={mid}&season_id={sid}&page_num={page}&page_size=30";
            using var request = AppHttp.CreateGet("https://api.bilibili.com/x/" + path,
                $"https://space.bilibili.com/{mid}/lists/{sid}");
            using var response = await client.SendAsync(request, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            var root = doc.RootElement;
            if (root.GetProperty("code").GetInt32() != 0)
                throw new InvalidDataException($"Bilibili 無法讀取清單（{Text(root, "message") ?? "請稍後重試"}）。");
            var data = root.GetProperty("data");
            var before = items.Count + skipped;
            if (source.IsDirectory)
            {
                data = data.GetProperty("items_lists");
                AddLists(data, "seasons_list", "season");
                AddLists(data, "series_list", "series");
            }
            else
            {
                if (data.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
                    title = Text(meta, "name") ?? title;
                foreach (var video in data.GetProperty("archives").EnumerateArray())
                {
                    if (video.ValueKind != JsonValueKind.Object || Text(video, "bvid") is not { } id
                        || !Regex.IsMatch(id, @"\ABV[A-Za-z0-9]{10}\z"))
                    {
                        skipped++;
                        continue;
                    }
                    items.Add(new($"https://www.bilibili.com/video/{id}", Text(video, "title") ?? id, Duration(video),
                        ThumbnailUrl: Cover(video)));
                }
            }

            var paging = data.GetProperty("page");
            var total = paging.GetProperty("total").GetInt32();
            if (total == 0)
                break;
            var size = paging.GetProperty(source.Series ? "size" : "page_size").GetInt32();
            if (size <= 0 || items.Count + skipped == before)
                throw new InvalidDataException($"「{title}」第 {page} 頁沒有內容，請稍後再試。");
            if ((long)page * size >= total)
                break;
        }
        return new(title, items, skipped);

        void AddLists(JsonElement data, string key, string type)
        {
            if (!data.TryGetProperty(key, out var lists) || lists.ValueKind != JsonValueKind.Array)
                return;
            foreach (var list in lists.EnumerateArray())
            {
                var meta = list.GetProperty("meta");
                var id = meta.GetProperty(type + "_id").GetInt64();
                var url = $"https://space.bilibili.com/{mid}/lists/{id}?type={type}";
                var name = Text(meta, "name") ?? id.ToString();
                var count = meta.GetProperty("total").GetInt32();
                if (count > 0)
                    items.Add(new(url, name, VideoCount: count, ThumbnailUrl: Cover(meta)));
                else
                    skipped++;
            }
        }
    }

    private static string? Text(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    /// <summary>
    /// The picture of one YouTube entry. A flat playlist lists the cover in every
    /// size it knows; the largest one is used, and the plain cover takes over
    /// when the source lists none.
    /// </summary>
    private static string YouTubeThumbnail(JsonElement entry, string id)
    {
        string? best = null;
        var bestArea = 0L;
        if (entry.TryGetProperty("thumbnails", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (Text(item, "url") is not { } url)
                    continue;
                var area = Math.Max(1L, Number(item, "width") * Number(item, "height"));
                if (area > bestArea)
                {
                    bestArea = area;
                    best = url;
                }
            }
        }

        if (best is not null)
            return best;
        if (Text(entry, "thumbnail") is { Length: > 0 } single)
            return single;
        return $"https://i.ytimg.com/vi/{id}/hqdefault.jpg";
    }

    /// <summary>The cover of a Bilibili video or list, served over a secure link.</summary>
    private static string? Cover(JsonElement entry)
    {
        var url = Text(entry, "pic") ?? Text(entry, "cover");
        if (string.IsNullOrWhiteSpace(url))
            return null;
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            url = "https://" + url["http://".Length..];
        return url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : null;
    }

    private static long Number(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out var number) ? number : 0;

    private static double? Duration(JsonElement entry) =>
        entry.TryGetProperty("duration", out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetDouble(out var seconds) && seconds is > 0 and < 86400000 ? seconds : null;
}
