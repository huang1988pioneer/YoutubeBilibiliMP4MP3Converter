using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace YoutubeOrBilibiliMP3Converter;

public sealed partial class MainWindow
{
    private PlaylistSelection? _playlist;
    private string? _playlistStatus;

    private async Task LoadPlaylistsAsync(PlaylistItem[] inputs, PlaylistSelection? parent = null)
    {
        CancelUrlParse();
        var generation = ++_probeGeneration;
        using var cancellation = new CancellationTokenSource();
        _parseCancellation = cancellation;
        var token = cancellation.Token;
        _parsedInfo = null;
        _shellFailures.Clear();
        _shellBatchSummary = null;
        var currentIndex = 0;
        _shellPhase = ShellPhase.Probing;
        _playlistStatus = "正在讀取播放清單…";
        RenderShell();
        try
        {
            var sources = inputs.Select(item => PlaylistSource.Parse(item.Url)).ToArray();
            var choosingLists = sources.Any(source => source?.IsDirectory == true);
            var groups = new List<PlaylistGroup>();
            for (var i = 0; i < inputs.Length; i++)
            {
                currentIndex = i;
                var item = inputs[i];
                var source = sources[i];
                if (source == null || source.IsDirectory != choosingLists)
                {
                    groups.Add(new("其他連結", [item]));
                    continue;
                }

                cancellation.CancelAfter(TimeSpan.FromSeconds(60));
                _playlistStatus = $"正在讀取播放清單（{i + 1} / {inputs.Length}）";
                if (_shellStatusLine != null)
                    _shellStatusLine.Text = _playlistStatus;
                var group = source.Mid != null
                    ? await PlaylistReader.ReadBilibiliAsync(source, AppHttp.Shared, token,
                        item.VideoCount == null ? null : item.Title)
                    : await ReadYouTubePlaylistAsync(source, token);
                token.ThrowIfCancellationRequested();
                if (group.Items.Count == 0)
                    throw new InvalidDataException($"「{group.Title}」沒有可讀取的項目，請確認清單或存取權限。");
                groups.Add(group);
            }

            _playlist = new(groups, choosingLists, parent);
            if (parent == null)
                RememberShellUrl(string.Join(Environment.NewLine, inputs.Select(item => item.Url)));
            _shellPhase = ShellPhase.Playlist;
        }
        catch (Exception ex)
        {
            if (generation != _probeGeneration)
                return;

            AppendLog(ex.Message);
            var reason = ex switch
            {
                OperationCanceledException => "讀取播放清單逾時，請確認網路後重試。",
                InvalidDataException => ex.Message,
                HttpRequestException => $"無法連線至 Bilibili，請稍後再試。{ex.Message}",
                _ => "無法讀取播放清單，請確認連結和存取權限後再試。"
            };
            var failed = inputs[currentIndex];
            var number = parent?.Rows.FirstOrDefault(row => row.Item.Url == failed.Url)?.Number;
            ReportParseError(number == null ? $"第 {currentIndex + 1} 筆" : $"清單第 {number} 項",
                failed.Title, failed.Url, reason);
        }
        finally
        {
            if (_parseCancellation == cancellation)
            {
                _parseCancellation = null;
                _playlistStatus = null;
            }
        }
        RenderShell();
    }

    private async Task<PlaylistGroup> ReadYouTubePlaylistAsync(PlaylistSource source, CancellationToken token)
    {
        var tool = ToolLocator.FindExecutable("yt-dlp")
            ?? throw new InvalidDataException("請先安裝 yt-dlp 再讀取 YouTube 播放清單。");
        var probe = PlaylistReader.YouTubeProbe(tool, source, _cookiesFilePath);
        var (code, output, error) = await ToolProcess.RunAsync(probe, token);
        token.ThrowIfCancellationRequested();
        if (code != 0)
        {
            AppendLog(error);
            _offerYtDlpUpdate = DownloadFailureText.ShouldOfferYtDlpUpdate(error);
            throw new InvalidDataException(DownloadFailureText.Summarize("無法讀取 YouTube 播放清單。", error));
        }
        return PlaylistReader.ParseYouTube(output);
    }

    private void BackToPlaylist(PlaylistSelection? selection)
    {
        if (selection == null)
        {
            ShowInput(clear: false);
            return;
        }
        _playlist = selection;
        _shellPhase = ShellPhase.Playlist;
        RenderShell();
    }

    private void ContinuePlaylist(PlaylistSelection selection)
    {
        var selected = selection.Selected;
        if (selected.Length == 0)
            return;
        if (selection.ChoosingLists)
        {
            _ = LoadPlaylistsAsync(selected.Select(row => row.Item).ToArray(), selection);
            return;
        }

        if (FormatChoiceBuilder.PresetChoice(_formatPreset) is { } choice)
        {
            _ = DownloadChoiceAsync(choice);
            return;
        }

        // Flat metadata has no reliable per-video format or file size. These are quality
        // preferences. yt-dlp resolves them separately for each selected video.
        _formatChoices = FormatChoiceBuilder.Fallback();
        _formatIndex = _outputFormat == "MP3" ? _formatChoices.Count - 1
            : Math.Max(0, _formatChoices.FindIndex(choice => choice.Quality == _mp4Quality));
        _formatHover = -1;
        _shellPhase = ShellPhase.Picking;
        RenderShell();
    }

    private void BuildPlaylist(StackPanel page, ShellPalette palette, PlaylistSelection selection)
    {
        var lists = selection.ChoosingLists;
        var rows = selection.Rows;
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(Eyebrow(lists ? "Bilibili 合集與系列" : "播放清單", palette));
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        heading.Children.Add(new TextBlock
        {
            Text = lists ? "選擇播放清單" : "選擇影片",
            FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = palette.Primary,
            VerticalAlignment = VerticalAlignment.Center
        });
        var toggle = GhostButton(palette, "全選", () =>
        {
            var value = !rows.All(row => row.Selected);
            foreach (var row in rows)
                row.Selected = value;
            RenderShell();
        });
        Grid.SetColumn(toggle, 1);
        heading.Children.Add(toggle);
        body.Children.Add(heading);
        var next = PrimaryButton(palette, "", () => ContinuePlaylist(selection));
        var count = rows.Count(row => row.Selected);
        void RefreshCount()
        {
            toggle.Content = count == rows.Length ? "取消全選" : "全選";
            if (selection.PageCount > 1)
                toggle.Content += $"（共 {rows.Length} 筆）";
            var action = lists ? "查看影片" : _formatPreset == FormatPreset.ChooseLater ? "選擇格式" : SubmitLabel;
            next.Content = $"{action}（已選 {count} / {rows.Length}）";
            next.IsEnabled = count > 0;
            next.Opacity = count == 0 ? 0.45 : 1;
        }
        RefreshCount();

        var content = new StackPanel { Spacing = 6 };
        string? lastGroup = null;
        foreach (var row in selection.VisibleRows)
        {
            if (row.Group != lastGroup)
            {
                lastGroup = row.Group;
                content.Children.Add(new TextBlock
                {
                    Text = row.Group, FontSize = 15, FontWeight = FontWeight.SemiBold,
                    Foreground = palette.Accent, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 8, 0, 4)
                });
            }
            var item = row.Item;
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12 };
            line.Children.Add(BuildPlaylistThumbnail(item, palette));
            var check = BindCheck(palette, $"{row.Number}   {item.Title}", row.Selected, value =>
            {
                if (row.Selected == value)
                    return;
                row.Selected = value;
                count += value ? 1 : -1;
                RefreshCount();
            });
            check.HorizontalAlignment = HorizontalAlignment.Stretch;
            check.VerticalAlignment = VerticalAlignment.Center;
            Avalonia.Automation.AutomationProperties.SetName(check, item.Title);
            Grid.SetColumn(check, 1);
            line.Children.Add(check);
            var meta = new TextBlock
            {
                Text = item.VideoCount is int total ? $"{total} 支" : item.Duration != null ? FormatDuration(item.Duration) : "",
                FontSize = 13, Foreground = palette.Gray, VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(meta, 2);
            line.Children.Add(meta);
            content.Children.Add(line);
        }
        body.Children.Add(content);
        if (selection.PageCount > 1)
        {
            var pager = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 14,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var previous = GhostButton(palette, "上一頁", () => { selection.Page--; RenderShell(); });
            previous.IsEnabled = selection.Page > 0;
            pager.Children.Add(previous);
            pager.Children.Add(new TextBlock
            {
                Text = $"{selection.Page + 1} / {selection.PageCount}", Foreground = palette.Gray,
                VerticalAlignment = VerticalAlignment.Center, FontSize = 14
            });
            var following = GhostButton(palette, "下一頁", () => { selection.Page++; RenderShell(); });
            following.IsEnabled = selection.Page + 1 < selection.PageCount;
            pager.Children.Add(following);
            body.Children.Add(pager);
        }
        if (selection.Skipped + selection.Duplicates > 0)
            body.Children.Add(SectionLabel($"略過 {selection.Skipped} 個無法讀取的項目，合併 {selection.Duplicates} 個重複連結。", palette));
        if (!lists)
            body.Children.Add(BuildPresetSelector(palette, RefreshCount));
        body.Children.Add(next);
        if (selection.Parent != null)
            body.Children.Add(GhostButton(palette, "重選播放清單", () => BackToPlaylist(selection.Parent)));
        page.Children.Add(SurfaceCard(palette, body));
    }

    private void BuildPlaylistFormatHeader(StackPanel page, ShellPalette palette, PlaylistSelection selection)
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        var text = new StackPanel { Spacing = 6 };
        text.Children.Add(Eyebrow("播放清單", palette));
        text.Children.Add(new TextBlock
        {
            Text = $"為 {selection.Selected.Length} 支影片選擇格式", FontWeight = FontWeight.SemiBold,
            FontSize = 22, Foreground = palette.Primary, TextWrapping = TextWrapping.Wrap
        });
        text.Children.Add(SectionLabel("點選格式後依序下載，每支影片各存一個檔案。MP4 畫質依片源調整。", palette));
        header.Children.Add(text);
        var back = GhostButton(palette, "重選影片", () => BackToPlaylist(selection));
        Grid.SetColumn(back, 1);
        header.Children.Add(back);
        page.Children.Add(header);
    }
}
