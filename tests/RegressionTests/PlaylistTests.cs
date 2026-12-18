using YoutubeOrBilibiliMP3Converter;

internal static class PlaylistTests
{
    public static async Task RunAsync()
    {
        const string playlist = "https://www.youtube.com/playlist?list=OLAK5uy_example";
        const string watch = "https://www.youtube.com/watch?v=0123456789A&list=OLAK5uy_example&index=2";
        var pure = PlaylistSource.Parse(MainWindow.ExtractHttpUrls(playlist + "&si=share", false).Single());
        Check(pure?.Url == playlist, "A pure playlist is explicit even with the watch preference off");
        Check(PlaylistSource.Parse(MainWindow.ExtractHttpUrls(watch, false).Single()) == null,
            "Default watch URLs must keep playing just the linked video");
        Check(PlaylistSource.Parse(MainWindow.ExtractHttpUrls(watch, true).Single()) == pure,
            "An opted-in watch URL starts at the beginning of the playlist");
        Check(PlaylistSource.Parse("https://notyoutube.com/playlist?list=x") == null,
            "Reject misleading host names");
        var probe = PlaylistReader.YouTubeProbe("yt-dlp", pure!, null);
        Check(!probe.UseShellExecute && probe.CreateNoWindow && probe.ArgumentList.Contains("--flat-playlist")
            && probe.ArgumentList.Contains("--skip-download") && probe.ArgumentList.Contains("--yes-playlist")
            && probe.ArgumentList.Last() == playlist, "Use a windowless metadata-only request");

        var youtube = PlaylistReader.ParseYouTube("""
            {"title":"Album","entries":[
                {"id":"0123456789A","title":"First","duration":243,
                 "thumbnails":[{"url":"https://i.ytimg.com/vi/0123456789A/hqdefault.jpg?sqp=small","width":168,"height":94},
                               {"url":"https://i.ytimg.com/vi/0123456789A/hqdefault.jpg?sqp=large","width":336,"height":188}]},
                null,
                {"id":"0123456789B","title":"[Deleted video]"},
                {"id":"0123456789C","availability":"private"},
                {"id":"--option","url":"file:///invalid"},
                {"id":"0123456789D","title":"Last","url":"https://example.org/"},
                {"id":"0123456789A","title":"First again"}
            ]}
            """);
        var tracks = new PlaylistSelection([youtube], false);
        Check(tracks.Selected.Length == 2 && tracks.Skipped == 4 && tracks.Duplicates == 1,
            "Skip unavailable and duplicate entries");
        Check(tracks.Rows[0].Item.Duration == 243 && tracks.Rows[1].Item.Url == "https://www.youtube.com/watch?v=0123456789D",
            "Keep order and create individual YouTube links from video IDs");
        Check(tracks.Rows[0].Item.ThumbnailUrl == "https://i.ytimg.com/vi/0123456789A/hqdefault.jpg?sqp=large",
            "Use the largest cover the playlist lists");
        Check(tracks.Rows[1].Item.ThumbnailUrl == "https://i.ytimg.com/vi/0123456789D/hqdefault.jpg",
            "Fall back to the plain cover when the playlist lists none");
        tracks.Rows[0].Selected = false;
        Check(tracks.Selected.Single().OutputTemplate == "02 - %(title)s.%(ext)s", "Numbering survives deselection");

        var many = new PlaylistSelection([new PlaylistGroup("long",
            Enumerable.Range(1, 35).Select(i => new PlaylistItem($"https://youtu.be/{i:D11}", $"Track {i}")).ToList())], false);
        many.VisibleRows.First().Selected = false;
        many.Page = 2;
        Check(many.PageCount == 3 && many.VisibleRows.Count() == 11 && many.VisibleRows.Last().Number == "35"
            && many.Selected.Length == 34, "Paging must retain choices from other pages");

        many.SelectFailed(new HashSet<string> { many.Rows[15].Item.Url });
        Check(many.Selected.Single().Number == "16" && many.Page == 1, "Retry only failed videos on the correct page");

        const string space = "https://space.bilibili.com/123/lists";
        var index = PlaylistSource.Parse(space + "/")!;
        Check(index.IsDirectory && PlaylistSource.Parse(space)!.IsDirectory, "Both forms of Bilibili list index");
        Check(PlaylistSource.Parse(space + "/123/extra") == null &&
            PlaylistSource.Parse("https://www.bilibili.com/video/BV1PLxv6gEpL") == null,
            "Ordinary Bilibili videos are not list indexes");
        using var client = new HttpClient(new FixtureApi());
        var directory = await PlaylistReader.ReadBilibiliAsync(index, client, default);
        var picker = new PlaylistSelection([directory], true);
        Check(picker.Rows.Length == 2 && picker.Selected.Length == 0 && picker.Rows[0].Item.VideoCount == 2,
            "Present both list types without automatically choosing an entire space");
        Check(picker.Rows[0].Item.ThumbnailUrl == "https://i2.hdslb.com/bfs/archive/season.jpg"
            && picker.Rows[1].Item.ThumbnailUrl == "https://i0.hdslb.com/bfs/archive/series.jpg",
            "Keep the cover of every list");
        var season = PlaylistSource.Parse(directory.Items[0].Url)!;
        var series = PlaylistSource.Parse(directory.Items[1].Url)!;
        Check(season is { ListId: "9", Series: false } && series is { ListId: "10", Series: true },
            "Keep season and series IDs distinct");
        var videos = await PlaylistReader.ReadBilibiliAsync(season, client, default);
        var extra = await PlaylistReader.ReadBilibiliAsync(series, client, default, directory.Items[1].Title);
        var selected = new PlaylistSelection([videos, extra], false, picker);
        Check(videos.Items.Count == 2 && videos.Items[1].Title == "Second" && extra.Title == "Series",
            "Read every archive page beyond the index previews");
        Check(videos.Items[0].ThumbnailUrl == "https://i2.hdslb.com/bfs/archive/first.jpg",
            "Keep the cover of every video");
        Check(selected.Selected.Length == 2 && selected.Duplicates == 1 && selected.Parent == picker,
            "Merge overlapping collections and retain the parent picker");
        try
        {
            await PlaylistReader.ReadBilibiliAsync(PlaylistSource.Parse(space + "/11")!, client, default);
            throw new InvalidOperationException("API errors must not look like successful empty playlists");
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("unavailable")) { }
        Console.WriteLine("PASS: YouTube and Bilibili playlist selection, pagination and numbering");
    }

    private static void Check(bool result, string message)
    {
        if (!result)
            throw new InvalidOperationException(message);
    }

    private sealed class FixtureApi : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var url = request.RequestUri!;
            Check(url.Host == "api.bilibili.com" && request.Headers.Referrer?.Host == "space.bilibili.com",
                "Bilibili requests must use the space referrer");
            var json = url.PathAndQuery switch
            {
                "/x/polymer/web-space/seasons_series_list?mid=123&page_num=1&page_size=20" => """
                    {"code":0,"data":{"items_lists":{"page":{"total":2,"page_size":20},
                    "seasons_list":[{"meta":{"name":"Season","season_id":9,"total":2,
                        "cover":"http://i2.hdslb.com/bfs/archive/season.jpg"},"archives":[]}],
                    "series_list":[{"meta":{"name":"Series","series_id":10,"total":1,
                        "cover":"https://i0.hdslb.com/bfs/archive/series.jpg"}}]}}}
                    """,
                "/x/polymer/web-space/seasons_archives_list?mid=123&season_id=9&page_num=1&page_size=30" => """
                    {"code":0,"data":{"page":{"total":2,"page_size":1},"meta":{"name":"Season"},
                    "archives":[{"bvid":"BV1PLxv6gEpL","title":"First","duration":42,
                        "pic":"http://i2.hdslb.com/bfs/archive/first.jpg"}]}}
                    """,
                "/x/polymer/web-space/seasons_archives_list?mid=123&season_id=9&page_num=2&page_size=30" => """
                    {"code":0,"data":{"page":{"total":2,"page_size":1},
                    "archives":[{"bvid":"BV1qAyQzMEfT","title":"Second"}]}}
                    """,
                "/x/series/archives?mid=123&series_id=10&pn=1&ps=30" => """
                    {"code":0,"data":{"page":{"total":1,"size":30},
                    "archives":[{"bvid":"BV1qAyQzMEfT","title":"Duplicate"}]}}
                    """,
                "/x/polymer/web-space/seasons_archives_list?mid=123&season_id=11&page_num=1&page_size=30" =>
                    """{"code":-404,"message":"unavailable"}""",
                _ => throw new InvalidOperationException("Unexpected endpoint " + url)
            };
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(json) });
        }
    }
}
