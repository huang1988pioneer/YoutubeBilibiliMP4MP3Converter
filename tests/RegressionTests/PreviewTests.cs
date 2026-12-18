using YoutubeOrBilibiliMP3Converter;

internal static class PreviewTests
{
    public static void Run()
    {
        Check(CoverArt.WebUrl("NA") == null && CoverArt.WebUrl("file:///tmp/image.png") == null,
            "A missing or non-web thumbnail cannot become a download preview");
        Check(CoverArt.WebUrl("//i0.hdslb.com/a.jpg") == "https://i0.hdslb.com/a.jpg"
              && CoverArt.WebUrl("http://i0.hdslb.com/b.jpg") == "https://i0.hdslb.com/b.jpg",
            "Normalize covers supplied by Bilibili");
        const string cover = "https://i.ytimg.com/vi/Abcdefgh_-0/hqdefault.jpg";
        Check(CoverArt.YouTubeCover("https://youtu.be/Abcdefgh_-0?t=1") == cover
              && CoverArt.YouTubeCover("https://www.youtube.com/watch?v=Abcdefgh_-0&list=abc") == cover,
            "Read an old media source tag without losing the case of the video ID");
        Check(CoverArt.YouTubeCover("https://example.org/watch?v=Abcdefgh_-0") == null
              && CoverArt.YouTubeCover("https://youtube.com/playlist?list=Abcdefgh_-0") == null
              && CoverArt.YouTubeCover("https://youtu.be/bad") == null,
            "Do not guess a thumbnail from unrelated or incomplete tags");

        var progress = DownloadProgress.Parse("[download]  54.3% of ~47.00MiB at  8.30MiB/s ETA 00:12");
        Check(progress is not null, "A yt-dlp progress line must be recognized");
        Check(Math.Abs(progress!.Value.Percent - 54.3) < 0.01, "Read the finished percentage");
        Check(progress.Value.Speed == "8.30MiB/s", "Read the download speed");
        Check(progress.Value.Eta == TimeSpan.FromSeconds(12), "Read the remaining time yt-dlp reports");

        var withoutEta = DownloadProgress.Parse("[download]  12.0% of ~47.00MiB at  1.20MiB/s");
        Check(withoutEta is not null && withoutEta.Value.Eta is null,
            "A line without an ETA reports no remaining time");

        var unknownEta = DownloadProgress.Parse("[download]   0.0% of 47.00MiB at Unknown B/s ETA Unknown");
        Check(unknownEta is not null && unknownEta.Value.Eta is null,
            "An unknown ETA is not shown as a remaining time");

        Check(DownloadProgress.Parse("[download] Destination: song.mp4") is null,
            "Only progress lines carry a percentage");
        Check(DownloadProgress.Parse("[Merger] Merging formats") is null,
            "Merging lines are not progress lines");
        Check(DownloadProgress.Parse(null) is null, "An empty line is not progress");

        Check(DownloadProgress.ParseEta("01:05") == TimeSpan.FromSeconds(65), "Read MM:SS");
        Check(DownloadProgress.ParseEta("1:02:03") == TimeSpan.FromHours(1) + TimeSpan.FromSeconds(123),
            "Read H:MM:SS");
        Check(DownloadProgress.ParseEta("nope") is null, "Ignore a broken remaining time");
        Check(DownloadProgress.ParseEta(null) is null, "Ignore a missing remaining time");

        Check(DownloadProgress.EstimateEta(50, TimeSpan.FromSeconds(30)) == TimeSpan.FromSeconds(30),
            "Halfway through after 30 seconds leaves about 30 seconds");
        Check(DownloadProgress.EstimateEta(0, TimeSpan.FromSeconds(30)) is null,
            "No remaining time before the first progress report");
        Check(DownloadProgress.EstimateEta(100, TimeSpan.FromSeconds(30)) is null,
            "No remaining time once the download is finished");

        Check(DownloadProgress.FormatEta(TimeSpan.FromSeconds(12)) == "00:12", "Show the remaining time as MM:SS");
        Check(DownloadProgress.FormatEta(TimeSpan.FromSeconds(65)) == "01:05", "Keep the minutes padded");
        Check(DownloadProgress.FormatEta(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(123)) == "1:02:03",
            "Show hours only when the download takes that long");

        // The preview reads the cover image and the title out of a yt-dlp document.
        const string payload = """
            {
                "title": "野球な乙女のポリシ",
                "duration": 660.5,
                "thumbnail": "http://i2.hdslb.com/bfs/archive/cover.jpg",
                "webpage_url": "https://www.bilibili.com/video/BV1PLxv6gEpL",
                "id": "BV1PLxv6gEpL",
                "extractor_key": "BiliBili",
                "channel": "測試頻道",
                "upload_date": "20260718"
            }
            """;
        using var document = System.Text.Json.JsonDocument.Parse(payload);
        var (info, choices) = MainWindow.ReadVideoInfoPayload(document.RootElement,
            "https://www.bilibili.com/video/BV1PLxv6gEpL");
        Check(info.Title == "野球な乙女のポリシ", "The preview shows the video title");
        Check(info.ThumbnailUrl == "http://i2.hdslb.com/bfs/archive/cover.jpg",
            "The preview shows the cover image the source provides");
        Check(info.DurationSeconds == 660.5, "The preview shows the duration");
        Check(info.ChannelName == "測試頻道", "The preview keeps the channel name");
        Check(choices.Count > 0, "The video document still produces its format list");

        // A document without a cover image must not invent one.
        using var bare = System.Text.Json.JsonDocument.Parse("""{"title":"沒有封面"}""");
        var (bareInfo, _) = MainWindow.ReadVideoInfoPayload(bare.RootElement, "https://youtu.be/abcdefghijk");
        Check(bareInfo.ThumbnailUrl is null, "A link without a cover image simply has none");

        // The link preview reads every pasted link, not only the first one.
        var links = MainWindow.ExtractHttpUrls(
            "https://www.youtube.com/watch?v=iCSJzOwJA18 https://www.bilibili.com/video/BV1PLxv6gEpL",
            false);
        Check(links.Length == 2, "Both pasted links are previewed");
        Check(links[0].Contains("youtube.com") && links[1].Contains("bilibili.com"),
            "The preview keeps the order of the pasted links");
    }

    private static void Check(bool actual, string message)
    {
        if (!actual)
        {
            throw new InvalidOperationException(message);
        }
    }
}
