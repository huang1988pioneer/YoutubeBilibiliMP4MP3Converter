using YoutubeOrBilibiliMP3Converter;

if (args is ["--noisy-probe"])
{
    Console.Error.Write(new string('w', 1024 * 1024));
    Console.Write("metadata");
    return 0;
}
if (args is ["--stalled-probe"])
{
    await Task.Delay(Timeout.Infinite);
    return 1;
}

var root = Path.Combine(Path.GetTempPath(), $"converter-cookie-regression-{Guid.NewGuid():N}");
var local = Path.Combine(root, "Local");
var roaming = Path.Combine(root, "Roaming");

try
{
    var probe = ToolProcess.Create("dotnet", typeof(Program).Assembly.Location, "--noisy-probe");
    using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
    {
        var result = await ToolProcess.RunAsync(probe, deadline.Token);
        AssertTrue(result.ExitCode == 0 && result.Output == "metadata" && result.Error.Length == 1024 * 1024,
            "A full stderr pipe must not block metadata on stdout");
    }
    probe.ArgumentList[1] = "--stalled-probe";
    using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
    {
        try
        {
            await ToolProcess.RunAsync(probe, deadline.Token).WaitAsync(TimeSpan.FromSeconds(10));
            throw new InvalidOperationException("Cancellation must stop a stalled metadata probe");
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
    }
    Console.WriteLine("PASS: noisy and stalled metadata probes");

    foreach (var pixels in new Avalonia.PixelSize?[] { null, new(1920, 1080), new(1080, 1920), new(800, 800) })
        AssertTrue(MainWindow.PreviewBounds(pixels, compact: true) == new Avalonia.Size(320, 180),
            "Download and completion previews must fit a 320 by 180 frame");
    AssertTrue(MainWindow.PreviewBounds(new Avalonia.PixelSize(2560, 1080), compact: true)
        == new Avalonia.Size(320, 135), "Wide covers should only use the height they need");
    AssertTrue(MainWindow.PreviewBounds(new Avalonia.PixelSize(1920, 1080), compact: false)
        == new Avalonia.Size(816, 420), "Keep the format picker preview at its original size");
    Console.WriteLine("PASS: compact download and completion previews");

    // Regression: an installed/empty Chrome directory is not a usable cookie source.
    Directory.CreateDirectory(Path.Combine(local, "Google", "Chrome", "User Data"));
    AssertEqual(null, BrowserCookieLocator.FindWindowsBrowser(local, roaming),
        "Empty Chrome profile must not force --cookies-from-browser chrome");

    var chromeCookies = Path.Combine(local, "Google", "Chrome", "User Data", "Default", "Network", "Cookies");
    Directory.CreateDirectory(Path.GetDirectoryName(chromeCookies)!);
    File.WriteAllText(chromeCookies, "fixture");
    AssertEqual("chrome", BrowserCookieLocator.FindWindowsBrowser(local, roaming),
        "Chrome is selected only when its cookie database exists");
    AssertEqual("chrome", string.Join(",", BrowserCookieLocator.FindWindowsBrowsers(local, roaming)),
        "A Chrome-only machine offers exactly one cookie source");

    File.Delete(chromeCookies);
    var firefoxCookies = Path.Combine(roaming, "Mozilla", "Firefox", "Profiles", "profile.default", "cookies.sqlite");
    Directory.CreateDirectory(Path.GetDirectoryName(firefoxCookies)!);
    File.WriteAllText(firefoxCookies, "fixture");
    AssertEqual("firefox", BrowserCookieLocator.FindWindowsBrowser(local, roaming),
        "Firefox profile is detected by cookies.sqlite");
    AssertEqual("firefox", string.Join(",", BrowserCookieLocator.FindWindowsBrowsers(local, roaming)),
        "Chrome's locked cookie database must not hide Firefox as a fallback");

    // Both present: Chrome is preferred, but Firefox stays available as the next candidate
    // because yt-dlp cannot copy Chrome's database while Chrome is running.
    File.WriteAllText(chromeCookies, "fixture");
    AssertEqual("chrome,firefox", string.Join(",", BrowserCookieLocator.FindWindowsBrowsers(local, roaming)),
        "Every usable browser is listed so a failed one can be skipped");
    AssertEqual("chrome", BrowserCookieLocator.FindWindowsBrowser(local, roaming),
        "The single-browser helper still returns the preferred source");

    AssertTrue(CookieRetryPolicy.ShouldRetryWithoutAutomaticCookies(exitCode: 1, usedAutomaticCookies: true),
        "Failed automatic browser cookies must retry anonymously");
    AssertFalse(CookieRetryPolicy.ShouldRetryWithoutAutomaticCookies(exitCode: 1, usedAutomaticCookies: false),
        "Failed user-supplied cookies must not silently drop authentication");
    AssertFalse(CookieRetryPolicy.ShouldRetryWithoutAutomaticCookies(exitCode: 0, usedAutomaticCookies: true),
        "Successful downloads must not run twice");
    AssertFalse(CookieRetryPolicy.ShouldUseAutomaticCookies(
            automaticCookiesRequested: true,
            automaticCookiesUnavailable: true,
            isBilibiliUrl: true),
        "A browser cookie source that failed during parsing must stay disabled for downloading");
    AssertTrue(CookieRetryPolicy.ShouldUseAutomaticCookies(
            automaticCookiesRequested: true,
            automaticCookiesUnavailable: false,
            isBilibiliUrl: false,
            allowForAnySite: true),
        "YouTube 403 fallback may use browser cookies");

    AssertTrue(YoutubeDownloadPolicy.IsYouTubeUrl("https://www.youtube.com/watch?v=KDKU-ifLufQ"),
        "Standard watch URLs are YouTube");
    AssertTrue(YoutubeDownloadPolicy.IsYouTubeUrl("https://youtu.be/KDKU-ifLufQ"),
        "youtu.be short links are YouTube");
    AssertFalse(YoutubeDownloadPolicy.IsYouTubeUrl("https://www.bilibili.com/video/BV1xx411c7mD"),
        "Bilibili URLs are not YouTube");

    Directory.CreateDirectory(root);
    var settingsFile = Path.Combine(root, "settings.json");
    var historyFile = Path.Combine(root, "history.json");
    var song = Path.Combine(root, "一首歌.mp3");
    File.WriteAllText(song, "media");
    File.WriteAllText(settingsFile, "{}");
    var history = new ConversionHistory(historyFile);
    var secondWindow = new ConversionHistory(historyFile);
    var parseFailure = new DownloadFailure("2", "影片", "https://example.org/movie", "解析", "無法讀取");
    history.Remember(parseFailure.Url);
    history.RecordSuccess(song, "MP3", "https://i.ytimg.com/vi/Abcdefgh_-0/hqdefault.jpg");
    history.RecordFailure(parseFailure, "https://i0.hdslb.com/other.jpg");
    history.Remember(parseFailure.Url);
    var reopened = new ConversionHistory(historyFile);
    AssertTrue(reopened.Results.Count == 2 && reopened.Results[0].Failure == parseFailure &&
        reopened.Results[1].OutputPath == song && reopened.Results[1].Time != default,
        "Successful and failed conversions must survive a restart, newest first");
    AssertTrue(reopened.Links.Single() == parseFailure.Url, "Reusing a link should not duplicate it");
    AssertTrue(reopened.Results[0].ThumbnailUrl == "https://i0.hdslb.com/other.jpg" &&
        reopened.Results[1].ThumbnailUrl == "https://i.ytimg.com/vi/Abcdefgh_-0/hqdefault.jpg",
        "Each result keeps its own cover when history is reopened");
    reopened.Clear();
    var empty = new ConversionHistory(historyFile);
    AssertTrue(empty.Results.Count == 0 && empty.Links.Count == 0 && empty.Error == null,
        "Clearing conversion history must persist after a restart");
    AssertTrue(File.ReadAllText(song) == "media" && File.ReadAllText(settingsFile) == "{}",
        "Clearing history must preserve output files and settings");
    File.WriteAllText(historyFile, System.Text.Json.JsonSerializer.Serialize(new
    {
        Results = new[] { new { Time = DateTimeOffset.Now, Format = "MP3", OutputPath = song } },
        Links = Array.Empty<string>()
    }));
    var oldResult = new ConversionHistory(historyFile).Results.Single();
    AssertTrue(oldResult.OutputPath == song && oldResult.ThumbnailUrl == null,
        "History saved without thumbnail fields should open unchanged");
    history.Clear();
    history.Remember("https://example.org/next");
    secondWindow.RecordFailure(parseFailure with { Format = "MP4" });
    var latest = new ConversionHistory(historyFile);
    AssertTrue(latest.Links.Count == 1 && latest.Results.Single().Failure?.Format == "MP4",
        "Another window must not restore cleared results or drop newer links");
    for (var i = 0; i < 101; i++)
    {
        latest.RecordSuccess(Path.Combine(root, $"{i}.mp4"), "MP4");
        if (i < 21) latest.Remember($"https://example.org/{i}");
    }
    var limited = new ConversionHistory(historyFile);
    AssertTrue(limited.Results.Count == 100 && limited.Links.Count == 20 &&
        limited.Links[0] == "https://example.org/20", "Bound saved results and links");
    File.WriteAllText(historyFile, "{");
    var damaged = new ConversionHistory(historyFile);
    AssertTrue(damaged.Error != null && damaged.Results.Count == 0, "Bad history should not block launch");
    damaged.RecordSuccess(song, "MP3");
    AssertTrue(new ConversionHistory(historyFile).Results.Single().OutputPath == song,
        "Saving a conversion should recover from broken history");
    Console.WriteLine("PASS: persistent conversion history and safe clearing");

    AppSettings ReadSettings() => AppSettings.Load(settingsFile);
    void SaveSettings(FormatPreset? preset, string actualFormat = "MP4") =>
        AppSettings.Save(root, 1, actualFormat, "720P", theme: "dark", outputPreset: preset, settingsPath: settingsFile);
    AssertTrue(ReadSettings().PreferredPreset == FormatPreset.ChooseLater, "First launch should ask for a format");
    File.WriteAllText(settingsFile, "{}");
    AssertTrue(ReadSettings().PreferredPreset == FormatPreset.ChooseLater, "No saved output format should ask first");
    foreach (var (legacy, expected) in new[] { ("MP3", FormatPreset.Mp3), ("MP4", FormatPreset.Mp4) })
    {
        File.WriteAllText(settingsFile, $$"""{"OutputFormat":"{{legacy}}"}""");
        AssertTrue(ReadSettings().PreferredPreset == expected, "Migrate the previous download format");
    }
    foreach (var preset in new[] { FormatPreset.Mp3, FormatPreset.Mp4, FormatPreset.ChooseLater })
    {
        SaveSettings(preset);
        AssertTrue(ReadSettings().PreferredPreset == preset, "Reopen immediately after choosing " + preset);
        SaveSettings(null, "MP3");
        var saved = ReadSettings();
        AssertTrue(saved.PreferredPreset == preset, "A later download must not replace the selected preset");
        AssertEqual("MP3", saved.OutputFormat, "The actual download format remains independent");
        AssertEqual("dark", saved.Theme, "Preserve other settings");
    }
    File.WriteAllText(settingsFile, """{"OutputPreset":"unknown","OutputFormat":"MP3","Theme":"dark"}""");
    AssertTrue(ReadSettings().PreferredPreset == FormatPreset.ChooseLater, "Unknown presets must not start a download");
    AssertEqual("dark", ReadSettings().Theme, "An unknown preset must not reset unrelated preferences");
    Console.WriteLine("PASS: format preset persistence, legacy migration and independent download choices");

    var originalVideo = Path.Combine(root, "01 - Song.mp4");
    File.WriteAllText(originalVideo, "keep this video");
    string stagingFolder;
    using (var audio = new Mp3Staging())
    {
        stagingFolder = audio.Folder;
        var source = Path.Combine(audio.Folder, "01 - Song.mp3");
        File.WriteAllText(source, "first audio");
        File.WriteAllText(Path.ChangeExtension(source, ".mp4"), "temporary source");
        var originalAudio = Mp3Staging.Publish(audio.CompletedFiles().Single(), root, false);
        AssertEqual("keep this video", File.ReadAllText(originalVideo), "MP3 extraction must isolate same-named videos");
        File.WriteAllText(source, "second audio");
        var second = Mp3Staging.Publish(source, root, true);
        AssertEqual("01 - Song (2).mp3", Path.GetFileName(second), "Number repeated audio exports");
        AssertEqual("first audio", File.ReadAllText(originalAudio), "Existing MP3s must survive another export");
    }
    AssertFalse(Directory.Exists(stagingFolder), "Remove only the job's temporary files");
    AssertEqual("keep this video", File.ReadAllText(originalVideo), "MP4 must remain after staging is cleaned");
    Console.WriteLine("PASS: same-title MP4 and MP3 coexist");

    await PlaylistTests.RunAsync();

    PreviewTests.Run();
    Console.WriteLine("PASS: link preview and download progress tests");

    string[] batchUrls = [
        "https://www.youtube.com/watch?v=iCSJzOwJA18",
        "https://www.youtube.com/watch?v=cevOKkYWqHU",
        "https://www.youtube.com/watch?v=AIVNLHxs9fU",
        .. Enumerable.Range(4, 6).Select(i => $"https://youtu.be/{i:D11}")
    ];
    foreach (var count in new[] { 1, 3, 6, 9 })
    {
        var expected = batchUrls.Take(count).ToArray();
        foreach (var separator in new[] { " ", "\u00a0", "\r\n", "\t" })
        {
            var input = string.Join(separator, expected);
            AssertTrue(expected.SequenceEqual(MainWindow.ExtractHttpUrls(input, false)),
                $"Keep {count} links in input order");
            var markdown = string.Join(separator, expected.Select(url => $"[{url}]({url})"));
            AssertTrue(expected.SequenceEqual(MainWindow.ExtractHttpUrls(markdown + " " + expected[0], false)),
                $"Keep all {count} Markdown targets once");
        }
    }
    AssertTrue(MainWindow.ExtractHttpUrls("httpwhatever ftp://invalid", false).Length == 0,
        "Reject non-HTTP input");

    var selector = YoutubeDownloadPolicy.GetMp4FormatSelector("1080P");
    var retrySelector = YoutubeDownloadPolicy.GetMp4FormatSelector("1080P", compatibilityRetry: true);
    AssertTrue(retrySelector.Contains("vcodec^=avc1", StringComparison.Ordinal),
        "403 retries should prefer H.264 to avoid blocked AV1 streams");
    AssertTrue(new[] { selector, retrySelector }.All(rule => rule.Split('/').All(branch => branch.Contains("height<=1080"))),
        "Neither normal nor retry rules can fall back to an uncapped stream");
    var mp4Command = ToolProcess.Create("yt-dlp");
    MainWindow.AddOutputFormatArguments(mp4Command, "MP4", "1080P", false);
    AssertTrue(mp4Command.ArgumentList.Contains("height,vcodec:h264,acodec:aac") && mp4Command.ArgumentList.Contains("--remux-video"),
        "Prioritize resolution, breaking ties by codec, and keep an MP4 container");
    AssertTrue(selector.Contains("height<=1080", StringComparison.Ordinal),
        "1080P selector must cap height");
    AssertTrue(YoutubeDownloadPolicy.GetMp4FormatSelector("4K").Contains("height<=2160", StringComparison.Ordinal),
        "4K selector must allow 2160");
    AssertTrue(YoutubeDownloadPolicy.GetMp4FormatSelector("1440P").Contains("height<=1440", StringComparison.Ordinal),
        "1440P selector must cap height at 1440");
    AssertEqual("720P", YoutubeDownloadPolicy.NormalizeQuality("720"),
        "Bare heights normalize to the P suffix");
    AssertEqual("4K", YoutubeDownloadPolicy.NormalizeQuality("2160p"),
        "2160p is stored as 4K");

    var choices = FormatChoiceBuilder.FromJson("""
        {
          "formats": [
            {"ext":"mp4","vcodec":"avc1","acodec":"mp4a","height":360,"tbr":500,"filesize":1000},
            {"ext":"mp4","vcodec":"avc1","acodec":"none","height":1080,"tbr":4000,"filesize":5000000},
            {"ext":"m4a","vcodec":"none","acodec":"mp4a","abr":128,"filesize":800000},
            {"ext":"mhtml","vcodec":"images","acodec":"none","height":100,"tbr":1}
          ]
        }
        """);
    AssertTrue(FormatChoiceBuilder.PresetChoice(FormatPreset.ChooseLater, choices) == null,
        "Choosing later must leave the format picker open");
    AssertEqual("audio", FormatChoiceBuilder.PresetChoice(FormatPreset.Mp3, choices)?.Kind, "MP3 preselection");
    AssertEqual("1080P", FormatChoiceBuilder.PresetChoice(FormatPreset.Mp4)?.Quality,
        "A mixed batch should resolve its 1080p ceiling per item");
    AssertEqual("1080P", FormatChoiceBuilder.PresetChoice(FormatPreset.Mp4, FormatChoiceBuilder.Fallback())?.Quality,
        "Do not auto-select 4K for the 1080p preset");
    AssertEqual("720P", FormatChoiceBuilder.PresetChoice(FormatPreset.Mp4,
        [new("video", "480P", "480p"), new("video", "720P", "720p"), new("audio", "", "mp3")])?.Quality,
        "A maximum of 720p should choose 720p even when formats are unsorted");
    AssertEqual("1080P", choices[0].Quality, "Highest video height is listed first");
    AssertTrue(choices[0].Label.Contains("1080p · mp4", StringComparison.Ordinal)
        && choices[0].Label.Contains("MB", StringComparison.Ordinal),
        "Video rows include height, container, and estimated size");
    AssertEqual("audio", choices[^1].Kind, "Audio-only mp3 is the last row");
    AssertTrue(choices[^1].Label.StartsWith("僅音訊", StringComparison.Ordinal),
        "Audio row is labeled in Chinese");
    AssertFalse(choices.Any(choice => choice.Label.StartsWith("100p", StringComparison.Ordinal)),
        "Storyboard images are not download choices");

    AssertTrue(YoutubeDownloadPolicy.LooksLikeHttpForbidden(
            "ERROR: unable to download video data: HTTP Error 403: Forbidden"),
        "yt-dlp 403 lines must trigger a compatibility retry");
    AssertFalse(YoutubeDownloadPolicy.LooksLikeHttpForbidden("download 100%"),
        "Successful progress is not a 403");
    AssertEqual("4", YoutubeDownloadPolicy.ConcurrentFragments("https://www.bilibili.com/video/BV1kQHs6cEpP").ToString(),
        "Bilibili keeps the fragment count modest so a real CDN throttle does not last longer");
    AssertTrue(YoutubeDownloadPolicy.BilibiliMediaHeaders().Contains(YoutubeDownloadPolicy.BilibiliCdnRangeHeader),
        "Bilibili media requests must send Range:bytes=0- or Tencent EdgeOne returns HTTP 567");
    AssertFalse(YoutubeDownloadPolicy.BilibiliPageHeaders.Contains(YoutubeDownloadPolicy.BilibiliCdnRangeHeader),
        "Search and webpage requests must not send the media Range header");
    AssertEqual("4", YoutubeDownloadPolicy.ConcurrentFragments("https://b23.tv/abc").ToString(),
        "Bilibili short links use the same fragment count");
    AssertEqual("4", YoutubeDownloadPolicy.ConcurrentFragments("https://www.youtube.com/watch?v=abc").ToString(),
        "YouTube uses fewer parallel fragments to avoid HTTP 403");
    AssertEqual("8", YoutubeDownloadPolicy.ConcurrentFragments("https://example.com/watch").ToString(),
        "Other sites use a middle fragment count");
    AssertTrue(YoutubeDownloadPolicy.LooksLikeOutdatedYtDlp(
            "WARNING: Your yt-dlp version (2026.03.17) is older than 90 days!"),
        "Outdated yt-dlp warning must be recognized");
    AssertTrue(YoutubeDownloadPolicy.OutdatedYtDlpHint(isMac: true).Contains("brew upgrade yt-dlp", StringComparison.Ordinal),
        "macOS hint must mention brew upgrade");

    AssertTrue(PlatformCopy.SupportedPlatformsLabel("osx").Contains("macOS", StringComparison.Ordinal),
        "macOS footer must not say Windows");
    AssertTrue(PlatformCopy.SupportedPlatformsLabel("windows").Contains("Windows 10/11", StringComparison.Ordinal),
        "Windows footer keeps the Windows label");
    var assemblyVersion = typeof(PlatformCopy).Assembly.GetName().Version;
    var expectedVersion = assemblyVersion is null
        ? "1.5.4"
        : $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}";
    AssertEqual(expectedVersion, PlatformCopy.DisplayVersion,
        "Footer/title version must come from the assembly");
    AssertTrue(!string.Equals(PlatformCopy.DisplayVersion, "1.0.0", StringComparison.Ordinal),
        "Displayed version must not stay frozen at 1.0.0");
    AssertTrue(PlatformCopy.SupportedPlatformsLabel("osx").Contains(PlatformCopy.DisplayVersion, StringComparison.Ordinal),
        "macOS footer must show the current assembly version");

    AssertEqual(null, ToolLocator.FindExecutable(""),
        "Empty tool names must not be treated as executables");
    AssertEqual(null, ToolLocator.FindExecutable("definitely-not-an-installed-tool-xyz"),
        "Missing tools must not be cached as a hit");
    var ytDlp = ToolLocator.FindExecutable("yt-dlp");
    if (ytDlp is not null)
    {
        AssertEqual(ytDlp, ToolLocator.FindExecutable("yt-dlp"),
            "Successful tool lookups must reuse the cached path");
    }

    AssertEqual("brew install yt-dlp ffmpeg", ToolSetupGuide.GetInstallCommand("osx", hasHomebrew: true),
        "macOS with Homebrew installs both tools via brew");
    AssertTrue(ToolSetupGuide.GetInstallCommand("osx", hasHomebrew: false).StartsWith(ToolSetupGuide.HomebrewInstallCommand, StringComparison.Ordinal),
        "macOS without Homebrew must install Homebrew first");
    AssertEqual("winget install yt-dlp.yt-dlp Gyan.FFmpeg", ToolSetupGuide.GetInstallCommand("windows", hasHomebrew: false),
        "Windows guide matches the README winget command");
    AssertTrue(ToolSetupGuide.SupportsOneClickInstall("osx") == ToolSetupGuide.HasHomebrew() && ToolSetupGuide.SupportsOneClickInstall("windows"),
        "macOS and Windows offer one-click install");
    AssertFalse(ToolSetupGuide.SupportsOneClickInstall("linux"),
        "Linux only shows a copyable command");
    foreach (var os in new[] { "osx", "windows", "linux" })
    {
        AssertTrue(ToolSetupGuide.GetSteps(os, hasHomebrew: false).Length > 0, $"{os} install guide needs steps");
    }
    foreach (var os in new[] { "osx", "windows" })
    {
        var installer = ToolSetupGuide.CreateInstaller(os);
        AssertTrue(installer.CreateNoWindow && !installer.UseShellExecute
            && installer.RedirectStandardOutput && installer.RedirectStandardError,
            "Installation must run inside the GUI");
        AssertEqual(os == "osx" ? "brew" : "winget.exe", Path.GetFileName(installer.FileName),
            "Launch the package manager directly");
    }

    var winget = YtDlpUpdater.CreateCommand("windows", @"C:\Users\Test\AppData\Local\Microsoft\WinGet\Links\yt-dlp.exe");
    AssertEqual("winget.exe", winget.FileName, "WinGet installations update through WinGet");
    AssertTrue(YtDlpUpdater.ManualUpdateHint(winget).Contains("winget upgrade yt-dlp.yt-dlp"),
        "A failed WinGet update includes the manual Windows command");
    AssertEqual("upgrade --id yt-dlp.yt-dlp --exact --source winget --disable-interactivity",
        string.Join(' ', winget.ArgumentList), "Only yt-dlp is targeted, without interactive prompts");
    var portable = YtDlpUpdater.CreateCommand("windows", @"D:\My Tools\yt-dlp.exe");
    AssertEqual(@"D:\My Tools\yt-dlp.exe", portable.FileName, "A portable copy updates itself");
    AssertEqual("--ignore-config -U", string.Join(' ', portable.ArgumentList),
        "The standalone update must not pick up configured downloads");
    AssertFalse(portable.UseShellExecute, "Update commands must not be interpreted by a shell");
    AssertTrue(portable.CreateNoWindow && winget.CreateNoWindow && probe.CreateNoWindow,
        "Metadata probes and tool updates must run without extra windows");

    if (!OperatingSystem.IsWindows())
    {
        var prefix = Path.Combine(root, "Test Homebrew");
        var bin = Directory.CreateDirectory(Path.Combine(prefix, "bin")).FullName;
        var cellar = Directory.CreateDirectory(Path.Combine(prefix, "Cellar", "yt-dlp", "1", "bin")).FullName;
        var tool = Path.Combine(bin, "yt-dlp");
        var target = Path.Combine(cellar, "yt-dlp");
        var brew = Path.Combine(bin, "brew");
        var version = Path.Combine(bin, "version");
        File.WriteAllText(version, "2026.08.19");
        File.WriteAllText(target, """
            #!/bin/sh
            test "$*" = "--ignore-config --version" || exit 2
            cat "$(dirname "$0")/version"
            """);
        File.WriteAllText(brew, """
            #!/bin/sh
            test "$*" = "upgrade yt-dlp" || exit 3
            echo 2026.12.01 > "$(dirname "$0")/version"
            """);
        File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        File.SetUnixFileMode(brew, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.CreateSymbolicLink(tool, target);
        var command = YtDlpUpdater.CreateCommand("osx", tool);
        AssertTrue(command.CreateNoWindow && !command.UseShellExecute,
            "Homebrew updates must not open a terminal");
        AssertEqual(brew, command.FileName, "Use the same Homebrew prefix as the active yt-dlp");
        AssertEqual("upgrade yt-dlp", string.Join(' ', command.ArgumentList), "Update only yt-dlp");
        AssertTrue(YtDlpUpdater.ManualUpdateHint(command).Contains("brew upgrade yt-dlp"),
            "A failed Homebrew update includes the manual macOS command");
        if (OperatingSystem.IsMacOS())
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var updated = await YtDlpUpdater.RunAsync(tool, timeout.Token);
            AssertTrue(updated.Success && updated.Message.Contains("2026.12.01"),
                "Read back the installed version after upgrading");
            var unchanged = await YtDlpUpdater.RunAsync(tool, timeout.Token);
            AssertTrue(unchanged.Success && unchanged.Message.Contains("版本未變"),
                "No available update must not look like a new version was installed");
            File.WriteAllText(brew, "#!/bin/sh\nexit 7\n");
            var failed = await YtDlpUpdater.RunAsync(tool, timeout.Token);
            AssertTrue(!failed.Success && failed.Message.Contains("brew upgrade yt-dlp"),
                "A failed update keeps a manual fallback");
        }
    }

    AssertEqual("會員影片", VideoAccess.Badge(VideoAccess.Classify("普通標題", null, "subscriber_only")),
        "YouTube subscriber_only is labeled as a member video");
    AssertEqual("付費影片", VideoAccess.Badge(VideoAccess.Classify("【充电专属】完整版", null, null)),
        "Bilibili charge-exclusive titles are labeled as paid");
    AssertEqual("會員影片", VideoAccess.Badge(VideoAccess.Classify("【会员专属】直播回放", "公开说明", "public")),
        "Member-only titles stay labeled even when availability says public");
    AssertEqual("付費影片", VideoAccess.Badge(VideoAccess.Classify("電影", null, "premium_only")),
        "premium_only is a paid video");
    AssertEqual(null, VideoAccess.Badge(VideoAccess.Classify("一般影片", "public description", "public")),
        "Public videos have no access badge");
    AssertTrue(VideoAccess.RequiresAccount(VideoAccess.Kind.Member)
        && VideoAccess.RequiresAccount(VideoAccess.Kind.Paid),
        "Member and paid videos must stay downloadable with an account");
    AssertTrue(VideoAccess.LooksLikeAccountRequired(
            "ERROR: [youtube] abc: Join this channel to get access to members-only content"),
        "yt-dlp members-only errors must request cookies");
    AssertFalse(VideoAccess.LooksLikeAccountRequired("[download] 100%"),
        "Progress lines are not access errors");

    var memberFailure = DownloadFailureText.Summarize(
        "正在轉換 1/1...",
        "ERROR: [youtube] abc: Join this channel to get access to members-only content\n轉換失敗，結束碼 1");
    AssertTrue(memberFailure.Contains("會員或付費", StringComparison.Ordinal),
        "Member download failures explain that cookies are required");
    AssertFalse(memberFailure.Contains("正在轉換", StringComparison.Ordinal),
        "The progress status is not the failure reason");

    var forbidden = DownloadFailureText.Summarize(
        "正在轉換 1/1...",
        "ERROR: unable to download video data: HTTP Error 403: Forbidden\n轉換失敗，結束碼 1");
    AssertTrue(forbidden.Contains("403", StringComparison.Ordinal),
        "403 failures keep the YouTube hint");
    AssertTrue(forbidden.Contains("cookies.txt", StringComparison.Ordinal),
        "A plain 403 still suggests importing cookies");
    AssertFalse(forbidden.Contains("正在轉換", StringComparison.Ordinal),
        "403 failures do not repeat the progress status");

    const string outdated = "WARNING: Your yt-dlp version (2026.08.19) is older than 90 days!\n";
    const string http403 = "ERROR: unable to download video data: HTTP Error 403: Forbidden";
    var outdatedForbidden = DownloadFailureText.Summarize("正在轉換 1/1...", outdated + http403 + "\n轉換失敗，結束碼 1");
    AssertTrue(outdatedForbidden.Contains("403") && outdatedForbidden.Contains("90 天"),
        "The update prompt explains both the server error and the warning");
    AssertFalse(outdatedForbidden.Contains("cookies.txt", StringComparison.Ordinal),
        "An outdated yt-dlp must be fixed before cookies are suggested");
    AssertTrue(DownloadFailureText.ShouldOfferYtDlpUpdate(outdated + http403),
        "The outdated 403 screen must offer a yt-dlp update");
    AssertTrue(DownloadFailureText.ShouldOfferYtDlpUpdate(http403),
        "A 403 without a version warning also offers an update");
    AssertTrue(DownloadFailureText.ShouldOfferYtDlpUpdate(outdated),
        "An outdated version can be updated even without a 403");
    AssertFalse(DownloadFailureText.ShouldOfferYtDlpUpdate("ERROR: Connection timed out"),
        "An unrelated network problem does not prompt a tool update");
    AssertFalse(DownloadFailureText.ShouldOfferYtDlpUpdate(outdated + "ERROR: members-only content"),
        "A member restriction takes priority over a version warning");
    AssertEqual("ERROR: [youtube] abc: Video unavailable",
        DownloadFailureText.Summarize("正在轉換 1/1...",
            outdated + "ERROR: [youtube] abc: Video unavailable\n轉換失敗，結束碼 1"),
        "An outdated version warning alone cannot establish a YouTube 403");
    AssertEqual("ERROR: [youtube] abc: Video unavailable",
        DownloadFailureText.Summarize(null, outdated + http403 + "\nERROR: [youtube] abc: Video unavailable"),
        "A previous attempt's 403 must not hide the last error");

    // Our own hint lines must never be echoed back as the failure reason.
    AssertEqual("ERROR: unable to download video data: HTTP Error 403: Forbidden",
        DownloadFailureText.PickUsefulLine(
            "yt-dlp 版本過舊（已超過 90 天），YouTube 容易出現 403。請在終端機執行：winget upgrade yt-dlp.yt-dlp\n"
            + "ERROR: unable to download video data: HTTP Error 403: Forbidden"),
        "The outdated hint itself is not the failure line");

    var throttled = DownloadFailureText.Summarize(
        "正在轉換 1/1...",
        "[download] Got error: HTTP Error 567: Unknown Status. Giving up after 8 retries\n轉換失敗，結束碼 1");
    AssertTrue(throttled.Contains("HTTP 567", StringComparison.Ordinal),
        "A Bilibili 567 is explained instead of the raw Unknown Status line");
    AssertEqual("0", YoutubeDownloadPolicy.MeasuredCdnCooldownMinutes.ToString(),
        "The probed EdgeOne cooldown is zero minutes");
    AssertTrue(throttled.Contains("空等不會解開", StringComparison.Ordinal),
        "The reminder must tell the user that waiting does not clear HTTP 567");
    AssertFalse(throttled.Contains("3–5", StringComparison.Ordinal),
        "The reminder must not ask for a 3–5 minute wait");
    AssertFalse(throttled.Contains("正在轉換", StringComparison.Ordinal),
        "A 567 failure does not repeat the progress status");

    var broken = new DownloadAttempt();
    broken.Record(DownloadAttempt.TitlePrefix + "第二首");
    broken.Record("ERROR: Postprocessing: unable to obtain file audio codec with ffprobe");
    var conversion = broken.Failure("清單第 02 項", "原始名稱", "https://example.com/b", "MP3", 1);
    AssertEqual("清單第 02 項 · MP3　第二首", conversion.Heading, "Match the playlist number and real title");
    AssertTrue(conversion.Reason.Contains("無法讀取音訊"), "Report the conversion error for this track");
    var unavailable = new DownloadAttempt();
    unavailable.Record("ERROR: HTTP Error 404: Not Found");
    var missing = unavailable.Failure("第 3 筆", "https://example.com/c", "https://example.com/c", "MP4", 1);
    AssertEqual("第 3 筆 · MP4", missing.Heading, "No duplicate URLs when the title is missing");
    AssertEqual("https://example.com/c", missing.Url, "The missing video's URL remains available");
    AssertTrue(missing.Reason.Contains("404") && !missing.Reason.Contains("音訊"), "Keep each video's own error");
    AssertEqual(missing.Url, missing.SourceUri?.AbsoluteUri, "Each failure opens its own original source");
    const string watchLink = "https://www.youtube.com/watch?v=abc123&list=test#item";
    AssertEqual(watchLink, (conversion with { Url = watchLink }).SourceUri?.AbsoluteUri,
        "Preserve the failed link's video and playlist parameters");
    foreach (var invalid in new[] { "file:///etc/hosts", "javascript:alert(1)", "not a URL", "custom:open" })
        AssertTrue((missing with { Url = invalid }).SourceUri == null, "Only web links can open externally");
    var retry = new DownloadAttempt(broken.Title);
    var bareRetry = retry.Failure("第 1 筆", "", "https://example.com/b", "MP3", 7);
    AssertTrue(bareRetry.Reason.Contains("結束碼 7") && bareRetry.Title == "第二首",
        "A silent retry keeps the title without leaking an older attempt's error");
    unavailable.Record(http403);
    AssertTrue(unavailable.Failure("第 3 筆", "", "", "MP4", 1).OfferUpdate && !conversion.OfferUpdate,
        "Update hints are scoped to the affected item");
    Console.WriteLine("PASS: item-specific link, title, playlist number, failure reason and retry");

    var bare = DownloadFailureText.Summarize("正在轉換 1/1...", "轉換失敗，結束碼 1");
    AssertTrue(bare.Contains("結束碼 1", StringComparison.Ordinal),
        "A bare exit code is still reported");
    AssertFalse(bare.StartsWith("正在轉換", StringComparison.Ordinal),
        "A bare failure does not lead with the progress status");

    Console.WriteLine("PASS: cookie handling regression tests");
    Console.WriteLine("PASS: YouTube 403 and yt-dlp update regression tests");
    Console.WriteLine("PASS: version and tool locator tests");
    Console.WriteLine("PASS: tool setup guide tests");
    return 0;
}
finally
{
    if (Directory.Exists(root))
    {
        Directory.Delete(root, recursive: true);
    }
}

static void AssertEqual(string? expected, string? actual, string message)
{
    if (!string.Equals(expected, actual, StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"{message}. Expected: {expected ?? "<null>"}; Actual: {actual ?? "<null>"}");
    }
}

static void AssertTrue(bool actual, string message)
{
    if (!actual)
    {
        throw new InvalidOperationException(message);
    }
}

static void AssertFalse(bool actual, string message) => AssertTrue(!actual, message);
