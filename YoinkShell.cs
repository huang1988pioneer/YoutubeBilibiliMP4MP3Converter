using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using IoPath = System.IO.Path;

namespace YoutubeOrBilibiliMP3Converter;

public sealed partial class MainWindow
{
    private enum ShellPhase
    {
        Input,
        Probing,
        Preview,
        Playlist,
        Picking,
        Downloading,
        Done,
        Error,
        History,
        Settings
    }

    private enum ShellTheme
    {
        Dark,
        Light,
        Auto
    }

    private sealed class ShellPalette
    {
        public required IBrush Background { get; init; }
        public required IBrush Surface { get; init; }
        public required IBrush Primary { get; init; }
        public required IBrush Gray { get; init; }
        public required IBrush Line { get; init; }
        public required IBrush ButtonFill { get; init; }
        public required IBrush ButtonText { get; init; }
        public required IBrush Track { get; init; }
        public required IBrush Warn { get; init; }
        public required IBrush Accent { get; init; }
        public required IBrush Soft { get; init; }
        public required IBrush Selection { get; init; }
        public required IBrush Signal { get; init; }
        public required IBrush GridLine { get; init; }
    }

    private sealed class FormatCard
    {
        public required Button Root { get; init; }
        public required Border Badge { get; init; }
        public required TextBlock BadgeText { get; init; }
        public required TextBlock Title { get; init; }
        public required TextBlock Detail { get; init; }
    }

    private const double StageWidth = 816;

    private static readonly string[] SpinFrames = ["⠋", "⠙", "⠹", "⠸", "⠼", "⠴", "⠦", "⠧", "⠇", "⠏"];

    private ShellPhase _shellPhase = ShellPhase.Input;
    private ShellTheme _shellTheme = ShellTheme.Light;
    private Border? _shellCenter;
    private ScrollViewer? _shellScroll;
    private Border? _shellPreviewFrame;
    private Control? _shellLayoutRoot;
    private bool _fittingWindow;
    private TextBox? _shellUrlBox;
    private TextBox? _shellSearchBox;
    private TextBlock? _shellHintText;
    private TextBlock? _shellStatusLine;
    private TextBlock? _shellSpinner;
    private ProgressBar? _shellProgressBar;
    private TextBlock? _shellProgressMeta;
    private TextBlock? _shellProgressPercent;
    private readonly List<FormatCard> _formatCards = [];
    private List<FormatChoiceBuilder.Choice> _formatChoices = [];
    private readonly ConversionHistory _history = new();
    private IReadOnlyList<string> _shellUrlHistory => _history.Links;
    private FormatPreset _formatPreset = FormatPreset.ChooseLater;
    private int _formatIndex;
    private int _formatHover = -1;
    private int _shellRecallIndex = -1;
    private int _shellSpinFrame;
    private int _probeGeneration;
    private bool _shellRendering;
    private bool _shellRecallSilent;
    private string? _shellBatchPosition;
    private string? _shellBatchSummary;
    private readonly List<DownloadFailure> _shellFailures = [];
    private bool _shellCancelRequested;
    private bool _shellProcessing;
    private bool _shellSearching;
    private double _shellPercent;
    private string _shellEta = "";
    private string _shellDraft = "";
    private string _shellSearchDraft = "";
    private string? _shellWarning;
    private string? _shellError;
    private bool _offerYtDlpUpdate;
    private bool _updatingYtDlp;
    private CancellationTokenSource? _toolUpdate;
    private (bool Success, string Message)? _ytDlpUpdateResult;
    private string? _shellDonePath;
    private IReadOnlyList<DownloadItemView> _shellDoneItems = [];
    private string? _shellClipboardUrl;
    private string _shellSpeed = "";
    private string _shellDownloadLabel = "";
    private DispatcherTimer? _shellSpinTimer;
    private Bitmap? _shellPreviewBitmap;
    private int _shellPreviewVersion;
    private string? _shellPreviewUrl;
    /// <summary>One preview card per pasted link.</summary>
    private List<LinkPreviewEntry> _linkPreviews = [];
    private bool _shellPreviewing;
    private string _shellPreviewStatus = "";
    private TextBlock? _shellPreviewStatusLine;
    private readonly List<Bitmap> _shellPreviewThumbnails = [];

    private Control CreateShellRoot()
    {
        _shellCenter = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(0)
        };
        _shellScroll = new ScrollViewer
        {
            Content = _shellCenter,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Brushes.Transparent
        };
        var scroll = _shellScroll;

        AddHandler(KeyDownEvent, OnShellKeyDown, RoutingStrategies.Tunnel);
        ActualThemeVariantChanged += (_, _) =>
        {
            if (_shellTheme == ShellTheme.Auto && !_shellRendering)
            {
                RenderShell();
            }
        };
        Activated += async (_, _) => await RefreshClipboardHintAsync();
        _shellSpinTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _shellSpinTimer.Tick += (_, _) =>
        {
            if (_shellSpinner is null)
            {
                return;
            }

            _shellSpinFrame = (_shellSpinFrame + 1) % SpinFrames.Length;
            _shellSpinner.Text = SpinFrames[_shellSpinFrame];
        };
        _shellSpinTimer.Start();
        Closing += (_, _) =>
        {
            _shellSpinTimer.Stop();
            _shellPreviewVersion++;
            _shellPreviewBitmap?.Dispose();
            ClearResultThumbnails();
        };

        RenderShell();
        return scroll;
    }

    private void RenderShell()
    {
        if (_shellCenter is null || _shellRendering)
        {
            return;
        }

        _shellRendering = true;
        try
        {
            if (_shellUrlBox is not null)
            {
                _shellDraft = _shellUrlBox.Text ?? "";
            }

            if (_shellSearchBox is not null)
            {
                _shellSearchDraft = _shellSearchBox.Text ?? "";
            }

            _shellUrlBox = null;
            _shellSearchBox = null;
            _shellHintText = null;
            _shellStatusLine = null;
            _shellSpinner = null;
            _shellProgressBar = null;
            _shellProgressMeta = null;
            _shellProgressPercent = null;
            _formatCards.Clear();
            _shellPreviewVersion++;
            _shellPreviewFrame = null;
            ClearResultThumbnails(keepDownloads: _shellPhase is ShellPhase.Downloading or ShellPhase.Done or ShellPhase.Error);

            ApplyShellTheme();
            var palette = CurrentPalette();
            var root = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Spacing = 0
            };
            root.Children.Add(BuildAppBar(palette));

            var page = new StackPanel
            {
                MaxWidth = StageWidth,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top,
                Spacing = 0
            };

            switch (_shellPhase)
            {
                case ShellPhase.Input:
                    BuildInput(page, palette);
                    break;
                case ShellPhase.Probing:
                    BuildProbing(page, palette);
                    break;
                case ShellPhase.Preview:
                    BuildPreview(page, palette);
                    break;
                case ShellPhase.Playlist:
                    BuildPlaylist(page, palette, _playlist!);
                    break;
                case ShellPhase.Picking:
                    BuildPicking(page, palette);
                    break;
                case ShellPhase.Downloading:
                    BuildDownloading(page, palette);
                    break;
                case ShellPhase.Done:
                    BuildDone(page, palette);
                    break;
                case ShellPhase.Error:
                    BuildError(page, palette);
                    break;
                case ShellPhase.History:
                    BuildHistory(page, palette);
                    break;
                case ShellPhase.Settings:
                    BuildSettings(page, palette);
                    break;
            }

            var stage = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MinHeight = 0,
                Padding = new Thickness(20, 28, 20, 28),
                Child = page
            };
            root.Children.Add(stage);
            _shellCenter!.Child = root;
            _shellLayoutRoot = root;
            FitWindowToContent(root);

            Dispatcher.UIThread.Post(() =>
            {
                if (_shellPhase == ShellPhase.Input)
                {
                    _shellUrlBox?.Focus();
                    _ = RefreshClipboardHintAsync();
                    return;
                }

                Focus();
            }, DispatcherPriority.Background);
        }
        finally
        {
            _shellRendering = false;
        }
    }

    private void ApplyShellTheme()
    {
        RequestedThemeVariant = _shellTheme switch
        {
            ShellTheme.Light => ThemeVariant.Light,
            ShellTheme.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        Background = CurrentPalette().Background;
    }

    private bool ShellIsDark() => _shellTheme switch
    {
        ShellTheme.Dark => true,
        ShellTheme.Light => false,
        _ => ActualThemeVariant == ThemeVariant.Dark
    };

    private ShellPalette CurrentPalette() => ShellIsDark()
        ? new ShellPalette
        {
            Background = Brush.Parse("#111A2C"),
            Surface = Brush.Parse("#1A263B"),
            Primary = Brush.Parse("#EDF3FF"),
            Gray = Brush.Parse("#B0BFD5"),
            Line = Brush.Parse("#394962"),
            ButtonFill = Brush.Parse("#AAC6FF"),
            ButtonText = Brush.Parse("#102449"),
            Track = Brush.Parse("#2C3C57"),
            Warn = Brush.Parse("#FFD390"),
            Accent = Brush.Parse("#AAC6FF"),
            Soft = Brush.Parse("#233651"),
            Selection = Brush.Parse("#668CAFFF"),
            Signal = Brush.Parse("#62CECD"),
            GridLine = Brush.Parse("#394F6C")
        }
        : new ShellPalette
        {
            Background = Brush.Parse("#F4F7FC"),
            Surface = Brush.Parse("#FFFFFF"),
            Primary = Brush.Parse("#172B4D"),
            Gray = Brush.Parse("#516580"),
            Line = Brush.Parse("#CEDAE9"),
            ButtonFill = Brush.Parse("#2855CA"),
            ButtonText = Brush.Parse("#FFFFFF"),
            Track = Brush.Parse("#DFE8F6"),
            Warn = Brush.Parse("#924516"),
            Accent = Brush.Parse("#2855CA"),
            Soft = Brush.Parse("#E7F0FE"),
            Selection = Brush.Parse("#664981F0"),
            Signal = Brush.Parse("#087F89"),
            GridLine = Brush.Parse("#CBDBF1")
        };

    private ShellTheme ParseShellTheme(string? theme) => theme?.Trim().ToLowerInvariant() switch
    {
        "dark" => ShellTheme.Dark,
        "auto" => ShellTheme.Auto,
        _ => ShellTheme.Light
    };

    private string ThemeLabel() => _shellTheme switch
    {
        ShellTheme.Light => "淺色",
        ShellTheme.Auto => "自動",
        _ => "深色"
    };

    private void CycleShellTheme()
    {
        _shellTheme = _shellTheme switch
        {
            ShellTheme.Dark => ShellTheme.Light,
            ShellTheme.Light => ShellTheme.Auto,
            _ => ShellTheme.Dark
        };
        SaveSettingsIfPossible();
        RenderShell();
    }

    private Control BuildPresetSelector(ShellPalette palette, Action changed)
    {
        var options = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        options.Children.Add(new TextBlock
        {
            Text = "輸出格式", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = palette.Primary,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0)
        });
        foreach (var (preset, label) in new[]
        {
            (FormatPreset.Mp4, "MP4（1080p 或以下）"), (FormatPreset.Mp3, "MP3"), (FormatPreset.ChooseLater, "之後再選")
        })
        {
            var option = new RadioButton
            {
                Content = label, GroupName = "OutputPreset", IsChecked = _formatPreset == preset,
                FontSize = 14, Foreground = palette.Primary, VerticalAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand), Padding = new Thickness(6, 0)
            };
            Avalonia.Automation.AutomationProperties.SetName(option, label);
            option.IsCheckedChanged += (_, _) =>
            {
                if (option.IsChecked != true)
                    return;
                _formatPreset = preset;
                SaveSettingsIfPossible(preset);
                changed();
                _shellUrlBox?.Focus();
            };
            options.Children.Add(option);
        }
        return options;
    }

    private string SubmitLabel => _formatPreset switch
    {
        FormatPreset.Mp4 => "下載 MP4",
        FormatPreset.Mp3 => "下載 MP3",
        _ => "查看格式"
    };

    private void BuildInput(StackPanel page, ShellPalette palette)
    {
        page.Children.Add(BuildInputBanner(palette));
        page.Children.Add(Gap(18));

        var editor = new StackPanel { Spacing = 12 };
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        heading.Children.Add(new TextBlock
        {
            Text = "影片或播放清單",
            FontSize = 20,
            FontWeight = FontWeight.SemiBold,
            Foreground = palette.Primary,
            VerticalAlignment = VerticalAlignment.Center
        });
        var paste = GhostButton(palette, "貼上", () => _ = PasteClipboardIntoUrlAsync());
        Grid.SetColumn(paste, 1);
        heading.Children.Add(paste);
        editor.Children.Add(heading);

        var box = new TextBox
        {
            Text = _shellDraft,
            PlaceholderText = "貼上 YouTube 或 Bilibili 影片、播放清單或空間合集網址…",
            PlaceholderForeground = palette.Gray,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 86,
            MaxHeight = 150,
            Background = palette.Background,
            BorderBrush = palette.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Foreground = palette.Primary,
            CaretBrush = palette.Accent,
            SelectionBrush = palette.Selection,
            FontSize = 15,
            Padding = new Thickness(12, 10),
            VerticalContentAlignment = VerticalAlignment.Top
        };
        Avalonia.Automation.AutomationProperties.SetName(box, "影片或播放清單");
        editor.Children.Add(box);
        var submit = PrimaryButton(palette, "查看格式", () => _ = SubmitShellUrlAsync(), enabled: !_updatingYtDlp);
        var previewLink = GhostButton(palette, "預覽連結", () => _ = StartLinkPreviewAsync());
        Avalonia.Automation.AutomationProperties.SetName(previewLink, "預覽連結");
        void UpdateCount()
        {
            var urls = ExtractHttpUrls(box.Text, _downloadPlaylist);
            submit.Content = _updatingYtDlp
                ? "正在更新 yt-dlp…"
                : urls.Any(url => PlaylistSource.Parse(url) != null) ? "查看播放清單"
                : urls.Length > 0 ? $"{SubmitLabel}（{urls.Length} 個連結）" : SubmitLabel;
            previewLink.IsEnabled = !_updatingYtDlp && urls.Length > 0;
        }
        editor.Children.Add(BuildPresetSelector(palette, UpdateCount));
        UpdateCount();
        box.TextChanged += (_, _) =>
        {
            UpdateCount();
            if (_shellHintText is not null && !string.Equals(_shellDraft, box.Text, StringComparison.Ordinal))
            {
                _shellWarning = null;
                _shellHintText.IsVisible = false;
            }
            if (_shellRecallSilent)
            {
                return;
            }

            _shellDraft = box.Text ?? "";
            _shellRecallIndex = -1;
        };
        _shellUrlBox = box;
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 12 };
        actions.Children.Add(new TextBlock
        {
            Text = "多個網址可用空格或換行分隔。Shift + Enter 換行。",
            Foreground = palette.Gray,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(previewLink, 1);
        actions.Children.Add(previewLink);
        Grid.SetColumn(submit, 2);
        actions.Children.Add(submit);
        editor.Children.Add(actions);

        _shellHintText = new TextBlock
        {
            Text = _shellWarning ?? "",
            Foreground = string.IsNullOrEmpty(_shellWarning) ? palette.Gray : palette.Warn,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = !string.IsNullOrEmpty(_shellWarning)
        };
        editor.Children.Add(_shellHintText);
        if (_ytDlpUpdateResult is { } result)
        {
            editor.Children.Add(UpdateNotice(palette, result.Message, result.Success));
        }
        page.Children.Add(SurfaceCard(palette, editor));
        page.Children.Add(Gap(14));
        page.Children.Add(BuildOutputLocation(palette));

        if (_toolsMissing)
        {
            page.Children.Add(Gap(16));
            page.Children.Add(BuildToolBanner(palette));
        }
    }

    private void BuildProbing(StackPanel page, ShellPalette palette)
    {
        var url = GetInputUrls().FirstOrDefault() ?? _shellDraft;
        _shellSpinner = new TextBlock
        {
            Text = SpinFrames[0],
            Foreground = palette.Accent,
            FontSize = 18,
            VerticalAlignment = VerticalAlignment.Center
        };
        _shellStatusLine = new TextBlock
        {
            Text = _playlistStatus ?? (string.IsNullOrWhiteSpace(_statusText.Text) ? "正在讀取影片資訊…" : _statusText.Text),
            Foreground = palette.Primary,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        var copy = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(_shellStatusLine);
        copy.Children.Add(new TextBlock
        {
            Text = TruncateMiddle(url, 64),
            Foreground = palette.Gray,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        row.Children.Add(_shellSpinner);
        Grid.SetColumn(copy, 1);
        copy.Margin = new Thickness(12, 0, 0, 0);
        row.Children.Add(copy);
        page.Children.Add(SurfaceCard(palette, row));
    }

    /// <summary>
    /// Link preview: one card per pasted link, with its cover image when the
    /// source provides one, so a batch of links can be checked before downloading.
    /// </summary>
    private void BuildPreview(StackPanel page, ShellPalette palette)
    {
        page.Children.Add(Eyebrow(
            _shellPreviewing ? "正在預覽連結" : $"連結預覽 · {_linkPreviews.Count} 個連結", palette));
        page.Children.Add(Gap(10));

        if (_shellPreviewing)
        {
            var status = new TextBlock
            {
                Text = _shellPreviewStatus.Length > 0 ? _shellPreviewStatus : "正在讀取影片資訊…",
                Foreground = palette.Primary,
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            _shellPreviewStatusLine = status;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var spinner = new TextBlock
            {
                Text = SpinFrames[0],
                Foreground = palette.Accent,
                FontSize = 18,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(spinner);
            Grid.SetColumn(status, 1);
            status.Margin = new Thickness(12, 0, 0, 0);
            row.Children.Add(status);
            page.Children.Add(SurfaceCard(palette, row));
            return;
        }

        if (_linkPreviews.Count == 0)
        {
            page.Children.Add(SurfaceCard(palette, new TextBlock
            {
                Text = "沒有可預覽的連結。",
                Foreground = palette.Gray,
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap
            }));
            return;
        }

        foreach (var entry in _linkPreviews)
        {
            page.Children.Add(SurfaceCard(palette, BuildPreviewCard(entry, palette)));
            page.Children.Add(Gap(10));
        }

        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 12 };
        actions.Children.Add(new TextBlock
        {
            Text = "確認無誤後再下載；預覽不會開始下載。",
            Foreground = palette.Gray,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });
        var back = GhostButton(palette, "返回", () => ShowInput(clear: false));
        Grid.SetColumn(back, 1);
        actions.Children.Add(back);
        var start = PrimaryButton(palette, SubmitLabel, () => _ = SubmitShellUrlAsync());
        Grid.SetColumn(start, 2);
        actions.Children.Add(start);
        page.Children.Add(actions);
    }

    private Control BuildPreviewCard(LinkPreviewEntry entry, ShellPalette palette)
    {
        var placeholder = new TextBlock
        {
            Text = "無預覽圖",
            Foreground = palette.Gray,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var image = new Image
        {
            Stretch = Stretch.UniformToFill,
            IsVisible = false
        };
        var thumb = new Border
        {
            Width = 168,
            Height = 96,
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
            Background = palette.Track,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = placeholder
        };
        if (!string.IsNullOrWhiteSpace(entry.ThumbnailUrl))
        {
            _ = LoadPreviewCardThumbnailAsync(entry.ThumbnailUrl, image, placeholder, thumb);
        }

        var copy = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0)
        };
        if (!string.IsNullOrWhiteSpace(entry.Error))
        {
            copy.Children.Add(new TextBlock
            {
                Text = "無法預覽這個連結",
                Foreground = palette.Warn,
                FontSize = 15,
                FontWeight = FontWeight.SemiBold
            });
            copy.Children.Add(new TextBlock
            {
                Text = entry.Error,
                Foreground = palette.Gray,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap
            });
        }
        else
        {
            copy.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.Title) ? "未知標題" : entry.Title,
                Foreground = palette.Primary,
                FontSize = 16,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            copy.Children.Add(new TextBlock
            {
                Text = DescribePreviewEntry(entry),
                Foreground = palette.Gray,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap
            });
        }

        copy.Children.Add(new TextBlock
        {
            Text = TruncateMiddle(entry.Url, 68),
            Foreground = palette.Gray,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(thumb);
        Grid.SetColumn(copy, 1);
        grid.Children.Add(copy);
        return grid;
    }

    private static string DescribePreviewEntry(LinkPreviewEntry entry)
    {
        var parts = new List<string>();
        parts.Add(YoutubeDownloadPolicy.IsYouTubeUrl(entry.Url) ? "YouTube" : "Bilibili");
        parts.Add(entry.Kind switch
        {
            "playlist" => "播放清單",
            "channel" => "頻道",
            _ => "影片"
        });
        if (entry.DurationSeconds is { } seconds)
        {
            parts.Add(FormatDuration(seconds));
        }
        if (entry.ItemCount is { } count)
        {
            parts.Add($"{count} 支影片");
        }
        return string.Join(" · ", parts);
    }

    private async Task LoadPreviewCardThumbnailAsync(
        string url,
        Image image,
        TextBlock placeholder,
        Border frame)
    {
        try
        {
            var referer = YoutubeDownloadPolicy.IsYouTubeUrl(url) ? null : "https://www.bilibili.com/";
            var bytes = await AppHttp.GetBytesAsync(url, referer);
            using var ms = new MemoryStream(bytes);
            var bitmap = new Bitmap(ms);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _shellPreviewThumbnails.Add(bitmap);
                frame.Child = image;
                image.Source = bitmap;
                image.IsVisible = true;
                placeholder.IsVisible = false;
            });
        }
        catch
        {
            // The cover image is optional — the placeholder stays in place.
        }
    }

    /// <summary>Read the metadata of every pasted link and show the preview cards.</summary>
    private async Task StartLinkPreviewAsync()
    {
        if (_shellPreviewing)
        {
            return;
        }

        if (_shellUrlBox is not null)
        {
            _shellDraft = _shellUrlBox.Text ?? "";
        }

        var urls = ExtractHttpUrls(_shellDraft, _downloadPlaylist);
        if (urls.Length == 0)
        {
            _shellWarning = "這看起來不是連結 — 請貼上完整網址";
            _shellPhase = ShellPhase.Input;
            RenderShell();
            return;
        }

        foreach (var bitmap in _shellPreviewThumbnails)
        {
            bitmap.Dispose();
        }
        _shellPreviewThumbnails.Clear();
        _linkPreviews = [];
        _shellPreviewStatus = "";
        _shellPreviewing = true;
        _shellPhase = ShellPhase.Preview;
        RenderShell();

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(45 * Math.Max(1, urls.Length)));
        try
        {
            var entries = await BuildLinkPreviewsAsync(urls, (done, total) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    _shellPreviewStatus = $"正在預覽 {done} / {total}…";
                    if (_shellPreviewStatusLine is not null)
                    {
                        _shellPreviewStatusLine.Text = _shellPreviewStatus;
                    }
                });
            }, cancellation.Token);
            if (_shellPhase != ShellPhase.Preview)
            {
                return;
            }

            _linkPreviews = entries;
        }
        catch (OperationCanceledException)
        {
            if (_shellPhase == ShellPhase.Preview)
            {
                _shellError = "預覽連結逾時，請稍後再試。";
                _shellPhase = ShellPhase.Error;
            }
        }
        catch (Exception ex)
        {
            if (_shellPhase == ShellPhase.Preview)
            {
                _shellError = ex.Message;
                _shellPhase = ShellPhase.Error;
            }
        }
        finally
        {
            _shellPreviewing = false;
            if (_shellPhase == ShellPhase.Preview)
            {
                RenderShell();
            }
        }
    }

    private void BuildPicking(StackPanel page, ShellPalette palette)
    {
        if (_formatChoices.Count == 0)
        {
            _formatChoices = FormatChoiceBuilder.Fallback();
        }

        if (_playlist != null)
            BuildPlaylistFormatHeader(page, palette, _playlist);
        else
            BuildVideoFormatHeader(page, palette);

        page.Children.Add(Gap(12));
        var rows = new StackPanel { Spacing = 6 };
        for (var index = 0; index < _formatChoices.Count; index++)
        {
            rows.Children.Add(BuildFormatRow(palette, index));
        }

        page.Children.Add(rows);
        PaintFormatRows();
    }

    private void BuildVideoFormatHeader(StackPanel page, ShellPalette palette)
    {
        var info = _parsedInfo;
        if (info == null)
        {
            page.Children.Add(Eyebrow($"為 {GetInputUrls().Length} 個連結選擇格式", palette));
            page.Children.Add(new TextBlock
            {
                Text = "無法預覽第一個連結。選好格式後會逐筆嘗試下載，並列出失敗項目。",
                Foreground = palette.Warn, FontSize = 14, TextWrapping = TextWrapping.Wrap
            });
            return;
        }
        var preview = BuildPreviewImage(palette, info.ThumbnailUrl, info.Url);
        if (preview is not null)
        {
            page.Children.Add(preview);
        }

        page.Children.Add(Eyebrow("選擇格式", palette));
        page.Children.Add(Gap(8));
        var badge = VideoAccess.Badge(info?.Access ?? VideoAccess.Kind.Public);
        if (badge is not null)
        {
            page.Children.Add(AccessBadge(palette, badge));
            page.Children.Add(Gap(8));
        }

        page.Children.Add(new TextBlock
        {
            Text = info?.Title ?? "影片",
            Foreground = palette.Primary,
            FontSize = 24,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 32
        });
        page.Children.Add(Gap(6));
        page.Children.Add(new TextBlock
        {
            Text = BuildVideoMeta(info),
            Foreground = palette.Gray,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrWhiteSpace(info?.AccessWarning))
        {
            page.Children.Add(Gap(8));
            page.Children.Add(new TextBlock
            {
                Text = info.AccessWarning,
                Foreground = palette.Warn,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap
            });
        }

        var extra = Math.Max(0, GetInputUrls().Length - 1);
        if (extra > 0)
        {
            page.Children.Add(Gap(8));
            page.Children.Add(new TextBlock
            {
                Text = $"另外 {extra} 個連結會套用同一個格式",
                Foreground = palette.Gray,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap
            });
        }
    }

    private Control BuildFormatRow(ShellPalette palette, int index)
    {
        var badgeText = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var badge = new Border
        {
            Width = 52,
            Height = 36,
            CornerRadius = new CornerRadius(6),
            Child = badgeText
        };
        var title = new TextBlock
        {
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = palette.Primary,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
        var detail = new TextBlock
        {
            FontSize = 13,
            Foreground = palette.Gray,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
        var copy = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 12,
            Margin = new Thickness(14, 0, 12, 0)
        };
        copy.Children.Add(title);
        copy.Children.Add(detail);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(badge);
        Grid.SetColumn(copy, 1);
        grid.Children.Add(copy);
        var row = new Button
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(10, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = grid
        };
        Avalonia.Automation.AutomationProperties.SetName(row, _formatChoices[index].Label);
        _formatCards.Add(new FormatCard
        {
            Root = row,
            Badge = badge,
            BadgeText = badgeText,
            Title = title,
            Detail = detail
        });
        var captured = index;
        row.PointerEntered += (_, _) =>
        {
            if (_formatHover == captured)
            {
                return;
            }

            _formatHover = captured;
            PaintFormatRows();
        };
        row.PointerExited += (_, _) =>
        {
            if (_formatHover != captured)
            {
                return;
            }

            _formatHover = -1;
            PaintFormatRows();
        };
        row.GotFocus += (_, _) =>
        {
            _formatIndex = captured;
            _formatHover = -1;
            PaintFormatRows();
        };
        row.Click += (_, _) =>
        {
            _formatIndex = captured;
            _formatHover = -1;
            PaintFormatRows();
            _ = DownloadCurrentChoiceAsync();
        };
        return row;
    }

    private void PaintFormatRows()
    {
        var palette = CurrentPalette();
        for (var index = 0; index < _formatCards.Count && index < _formatChoices.Count; index++)
        {
            var selected = index == _formatIndex;
            var choice = _formatChoices[index];
            var card = _formatCards[index];
            var (badge, title, detail) = DescribeChoice(choice);
            card.BadgeText.Text = badge;
            card.Title.Text = title;
            card.Detail.Text = detail;
            card.Root.Background = selected || index == _formatHover ? palette.Soft : palette.Surface;
            card.Root.BorderBrush = selected ? palette.Accent : palette.Line;
            card.Root.BorderThickness = new Thickness(1);
            card.Badge.Background = selected ? palette.Accent : palette.Track;
            card.BadgeText.Foreground = selected ? palette.ButtonText : palette.Primary;
        }
    }

    private static (string Badge, string Title, string Detail) DescribeChoice(FormatChoiceBuilder.Choice choice)
    {
        var size = SizeFromLabel(choice.Label);
        if (choice.Kind == "audio")
        {
            return ("MP3", "只要聲音", string.IsNullOrEmpty(size) ? "存成 MP3" : size);
        }

        var badge = choice.Quality.Equals("4K", StringComparison.OrdinalIgnoreCase)
            ? "4K"
            : choice.Quality.TrimEnd('P', 'p');
        return (badge, "MP4 影片", string.IsNullOrEmpty(size) ? "含畫面與聲音" : size);
    }

    private static string SizeFromLabel(string label)
    {
        var mark = label.LastIndexOf('~');
        return mark < 0 ? "" : "約 " + label[(mark + 1)..].Trim();
    }

    private Control DownloadDetails(ShellPalette palette, string title, TextBlock detail, CoverArt? cover)
    {
        var text = new StackPanel { Spacing = 4 };
        text.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = palette.Primary,
            FontSize = 20,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        text.Children.Add(detail);
        return WithResultThumbnail(text, cover, VerticalAlignment.Top);
    }

    private void BuildDownloading(StackPanel page, ShellPalette palette)
    {
        var title = _activeDownload?.Title ?? _parsedInfo?.Title ?? "正在儲存";
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(Eyebrow(_shellBatchPosition ?? "下載中", palette));
        var format = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(_shellDownloadLabel) ? "準備檔案" : FriendlyChoiceLabel(_shellDownloadLabel),
            Foreground = palette.Gray,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap
        };
        var thumbnail = _activeDownload is null ? _parsedInfo?.ThumbnailUrl : _activeDownload.ThumbnailUrl;
        body.Children.Add(DownloadDetails(palette, title, format,
            thumbnail is null ? null : new CoverArt(thumbnail, null)));
        _shellProgressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = _shellProcessing ? 100 : _shellPercent,
            Height = 12,
            Foreground = palette.Accent,
            Background = palette.Track,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 8, 0, 0)
        };
        _shellProgressPercent = new TextBlock
        {
            Text = _shellProcessing ? "100%" : $"{_shellPercent:0}%",
            Foreground = palette.Primary,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            MinWidth = 44,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var barRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        barRow.Children.Add(_shellProgressBar);
        Grid.SetColumn(_shellProgressPercent, 1);
        barRow.Children.Add(_shellProgressPercent);
        body.Children.Add(barRow);
        var metaRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 4, 0, 0)
        };
        if (_shellProcessing)
        {
            _shellSpinner = new TextBlock
            {
                Text = SpinFrames[0],
                Foreground = palette.Accent,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center
            };
            metaRow.Children.Add(_shellSpinner);
        }

        _shellProgressMeta = new TextBlock
        {
            Text = BuildProgressMetaText(),
            Foreground = palette.Gray,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        };
        metaRow.Children.Add(_shellProgressMeta);
        body.Children.Add(metaRow);
        if (_shellFailures.Count > 0)
        {
            var last = _shellFailures[^1];
            body.Children.Add(new TextBlock
            {
                Text = $"已有 {_shellFailures.Count} 筆失敗，最近一筆為 {last.Heading}",
                Foreground = palette.Warn, TextWrapping = TextWrapping.Wrap, FontSize = 14
            });
            AddFailureLink(body, palette, last);
        }
        page.Children.Add(SurfaceCard(palette, body));
    }

    private void AddFailureLink(StackPanel row, ShellPalette palette, DownloadFailure failure)
    {
        if (failure.SourceUri is not { } uri)
        {
            row.Children.Add(new SelectableTextBlock
            {
                Text = failure.Url, Foreground = palette.Gray, FontSize = 14, TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        var link = new HyperlinkButton
        {
            Padding = new Thickness(0, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = new TextBlock
            {
                Text = failure.Url, Foreground = palette.Accent, FontSize = 14,
                TextWrapping = TextWrapping.Wrap, TextDecorations = TextDecorations.Underline
            }
        };
        Avalonia.Automation.AutomationProperties.SetName(link, $"在瀏覽器開啟 {failure.Url}");
        ToolTip.SetTip(link, "在預設瀏覽器開啟原始連結");
        var error = new SelectableTextBlock
        {
            Foreground = palette.Warn, FontSize = 13, TextWrapping = TextWrapping.Wrap, IsVisible = false
        };
        link.Click += async (_, _) =>
        {
            try
            {
                if (await Launcher.LaunchUriAsync(uri))
                {
                    link.IsVisited = true;
                    error.IsVisible = false;
                    return;
                }
            }
            catch (Exception ex)
            {
                AppendLog(ex.Message);
            }
            error.Text = $"無法開啟預設瀏覽器，請複製連結手動開啟。\n{failure.Url}";
            error.IsVisible = true;
        };
        row.Children.Add(link);
        row.Children.Add(error);
    }

    private void AddFailureRow(StackPanel body, ShellPalette palette, DownloadFailure failure, CoverArt? cover = null)
    {
        var row = new StackPanel { Spacing = 5 };
        row.Children.Add(new SelectableTextBlock
        {
            Text = failure.Heading, Foreground = palette.Primary, FontSize = 16,
            FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap
        });
        AddFailureLink(row, palette, failure);
        row.Children.Add(new SelectableTextBlock
        {
            Text = failure.Reason, Foreground = palette.Warn, FontSize = 14, TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(new Border
        {
            BorderBrush = palette.Warn, BorderThickness = new Thickness(3, 0, 0, 0),
            Background = palette.Background, Padding = new Thickness(14, 10),
            Child = WithResultThumbnail(row, cover)
        });
    }

    private void AddFailureReport(StackPanel body, ShellPalette palette)
    {
        if (_shellFailures.Count == 0)
            return;

        if (_shellBatchSummary != null)
        {
            var header = new WrapPanel { ItemSpacing = 12, LineSpacing = 6 };
            header.Children.Add(SectionLabel("失敗項目", palette));
            if (_playlist is { } playlist)
            {
                header.Children.Add(GhostButton(palette, "只勾選失敗的影片", () =>
                {
                    playlist.SelectFailed(_shellFailures.Select(f => f.Url).ToHashSet(StringComparer.Ordinal));
                    BackToPlaylist(playlist);
                }));
            }
            else
            {
                header.Children.Add(GhostButton(palette, "只保留失敗的連結", () =>
                {
                    _shellDraft = string.Join(Environment.NewLine, _shellFailures.Select(f => f.Url));
                    ShowInput(clear: false);
                }));
            }
            body.Children.Add(header);
            foreach (var item in _shellDoneItems)
            {
                if (item.Failure is { } failure)
                    AddFailureRow(body, palette, failure, new CoverArt(item.ThumbnailUrl, null, failure.Url));
            }
            return;
        }
        foreach (var failure in _shellFailures)
            AddFailureRow(body, palette, failure);
    }

    private void BuildDone(StackPanel page, ShellPalette palette)
    {
        var partial = _shellFailures.Count > 0;
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(22),
            Background = partial ? palette.Warn : palette.Accent,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock
            {
                Text = partial ? "!" : "✓",
                Foreground = palette.ButtonText,
                FontSize = 20,
                FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        });
        body.Children.Add(new TextBlock
        {
            Text = _shellBatchSummary ?? "檔案已經存好",
            TextWrapping = TextWrapping.Wrap,
            Foreground = palette.Primary,
            FontSize = 24,
            FontWeight = FontWeight.SemiBold
        });
        var path = string.IsNullOrWhiteSpace(_shellDonePath) ? "輸出資料夾" : ShortenHome(_shellDonePath);
        var pathText = new TextBlock
        {
            Text = path,
            Foreground = palette.Gray,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        pathText.PointerPressed += (_, e) =>
        {
            OpenFinishedFile();
            e.Handled = true;
        };
        if (_shellDoneItems is [var single])
        {
            var title = single.Title == single.Url || string.IsNullOrWhiteSpace(single.Title)
                ? IoPath.GetFileNameWithoutExtension(single.OutputPath) ?? "影片" : single.Title;
            body.Children.Add(DownloadDetails(palette, title, pathText,
                new CoverArt(single.ThumbnailUrl, single.OutputPath)));
        }
        else
        {
            body.Children.Add(pathText);
        }

        AddFailureReport(body, palette);
        var actions = new WrapPanel { ItemSpacing = 10, LineSpacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        actions.Children.Add(PrimaryButton(palette, _shellBatchSummary is null ? "開啟檔案" : "開啟輸出資料夾", OpenFinishedFile));
        actions.Children.Add(GhostButton(palette, "再轉一支", () => ShowInput(clear: true)));
        body.Children.Add(actions);
        if (_shellDoneItems.Count > 1)
        {
            body.Children.Add(SectionLabel("已完成的檔案", palette));
            foreach (var item in _shellDoneItems)
            {
                if (item.State != DownloadState.Completed || item.OutputPath is not { } file)
                    continue;

                body.Children.Add(ClickLine(palette, IoPath.GetFileName(file),
                    $"{item.Position}  ·  {item.Format}  ·  開啟檔案",
                    () => OpenMediaFile(file, item.Format), new CoverArt(item.ThumbnailUrl, file)));
            }
        }
        page.Children.Add(SurfaceCard(palette, body));
    }

    private void BuildError(StackPanel page, ShellPalette palette)
    {
        var body = new StackPanel { Spacing = 10 };
        var canRetry = _offerYtDlpUpdate && _ytDlpUpdateResult is { Success: true };
        body.Children.Add(Eyebrow(canRetry ? "已檢查 yt-dlp" : "沒有完成", palette));
        body.Children.Add(new TextBlock
        {
            Text = canRetry ? _ytDlpUpdateResult?.Message : FirstNonEmpty(_shellError, "這個連結沒有轉成檔案。"),
            Foreground = palette.Primary,
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        AddFailureReport(body, palette);
        if (_offerYtDlpUpdate)
        {
            if (_ytDlpUpdateResult is { Success: false } failure)
            {
                body.Children.Add(UpdateNotice(palette, failure.Message, success: false));
            }

            var actions = new WrapPanel { ItemSpacing = 10, LineSpacing = 8 };
            actions.Children.Add(canRetry
                ? PrimaryButton(palette, "重新查看格式", () => _ = SubmitShellUrlAsync())
                : YtDlpUpdateButton(palette));
            actions.Children.Add(GhostButton(palette, "返回修改", () => ShowInput(clear: false)));
            body.Children.Add(actions);
        }
        else
        {
            body.Children.Add(PrimaryButton(palette, "返回修改", () => ShowInput(clear: false)));
        }
        if (_playlist != null)
            body.Children.Add(GhostButton(palette, _playlist.ChoosingLists ? "重選播放清單" : "重選影片",
                () => BackToPlaylist(_playlist)));
        page.Children.Add(SurfaceCard(palette, body));
    }

    private Button YtDlpUpdateButton(ShellPalette palette) =>
        PrimaryButton(palette, _updatingYtDlp ? "正在更新 yt-dlp…" : "更新 yt-dlp",
            () => _ = UpdateYtDlpAsync(), enabled: !_updatingYtDlp);

    private static TextBlock UpdateNotice(ShellPalette palette, string message, bool success) => new()
    {
        Text = message,
        Foreground = success ? palette.Primary : palette.Warn,
        FontSize = 14,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };

    private async Task UpdateYtDlpAsync()
    {
        if (_updatingYtDlp)
        {
            return;
        }

        if (_shellSearching || _toolInstallation != null)
        {
            SetStatus("請等搜尋或安裝完成再更新 yt-dlp。");
            return;
        }

        _updatingYtDlp = true;
        _ytDlpUpdateResult = null;
        RenderShell();
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            _toolUpdate = deadline;
            var path = ToolLocator.FindExecutable("yt-dlp");
            _ytDlpUpdateResult = path is null
                ? (false, "找不到 yt-dlp，請回首頁安裝。")
                : await YtDlpUpdater.RunAsync(path, deadline.Token);
        }
        catch (OperationCanceledException)
        {
            _ytDlpUpdateResult = (false, "更新逾時，請檢查網路連線後再試。");
        }
        catch (Exception ex)
        {
            _ytDlpUpdateResult = (false, $"無法更新 yt-dlp。{ex.Message}");
        }
        finally
        {
            _toolUpdate = null;
            _updatingYtDlp = false;
            if (_shellPhase is ShellPhase.Error or ShellPhase.Settings or ShellPhase.Input)
            {
                RenderShell();
            }
        }
    }

    private void BuildHistory(StackPanel page, ShellPalette palette)
    {
        var body = new StackPanel { Spacing = 8 };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new TextBlock
        {
            Text = "轉換紀錄",
            Foreground = palette.Primary,
            FontSize = 24,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        var confirm = new StackPanel { IsVisible = false, Spacing = 8 };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var clear = GhostButton(palette, "清除紀錄", () =>
        {
            confirm.IsVisible = true;
            actions.Children[0].Focus();
        });
        var empty = _history.Results.Count == 0 && _shellUrlHistory.Count == 0;
        clear.IsEnabled = !empty;
        Grid.SetColumn(clear, 1);
        header.Children.Add(clear);
        body.Children.Add(header);
        confirm.Children.Add(new TextBlock
        {
            Text = "確定清除所有轉換紀錄和最近連結？已下載的檔案會保留。",
            TextWrapping = TextWrapping.Wrap, Foreground = palette.Primary
        });
        actions.Children.Add(GhostButton(palette, "取消", () =>
        {
            confirm.IsVisible = false;
            clear.Focus();
        }));
        var remove = GhostButton(palette, "確認清除", () =>
        {
            _history.Clear();
            _shellRecallIndex = -1;
            RenderShell();
        });
        remove.Foreground = palette.Warn;
        actions.Children.Add(remove);
        confirm.Children.Add(actions);
        body.Children.Add(confirm);

        if (_history.Error != null)
            body.Children.Add(CenterText(_history.Error, palette.Warn, 14, FontWeight.Normal));
        else if (empty)
            body.Children.Add(CenterText("還沒有紀錄。", palette.Gray, 14, FontWeight.Normal));

        foreach (var result in _history.Results)
        {
            var time = result.Time.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
            var cover = new CoverArt(result.ThumbnailUrl, result.OutputPath, result.Failure?.Url);
            if (result.Failure is { } failure)
                AddFailureRow(body, palette, failure with { Number = $"{time} · 失敗 · {failure.Number}" }, cover);
            else if (result.OutputPath is { } path)
                body.Children.Add(ClickLine(palette, IoPath.GetFileNameWithoutExtension(path),
                    $"{time}  ·  完成  ·  {result.Format}  ·  {ShortenHome(path)}",
                    () => OpenMediaFile(path, result.Format), cover));
        }

        if (_shellUrlHistory.Count > 0)
        {
            body.Children.Add(SectionLabel("最近連結", palette));
            foreach (var url in _shellUrlHistory)
            {
                var captured = url;
                body.Children.Add(ClickLine(palette, captured, "再抓一次", () =>
                {
                    _shellDraft = captured;
                    _ = SubmitShellUrlAsync();
                }));
            }
        }

        _shellStatusLine = new TextBlock
        {
            Foreground = palette.Gray,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };
        body.Children.Add(_shellStatusLine);
        page.Children.Add(SurfaceCard(palette, body));
    }

    private void BuildSettings(StackPanel page, ShellPalette palette)
    {
        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(new TextBlock
        {
            Text = "儲存與搜尋設定",
            Foreground = palette.Primary,
            FontSize = 24,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 4, 0, 4)
        });
        body.Children.Add(SectionLabel("輸出資料夾", palette));
        var folder = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        folder.Children.Add(new TextBlock
        {
            Text = ShortenHome(_outputBox.Text ?? ""),
            Foreground = palette.Primary,
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var browse = GhostButton(palette, "瀏覽", () => ChooseFolderAsync(this, new RoutedEventArgs()));
        Grid.SetColumn(browse, 1);
        folder.Children.Add(browse);
        body.Children.Add(folder);

        body.Children.Add(BindCheck(palette, "搭配字幕（外掛 .srt，MP4 內嵌，MP3 產生 .lrc）", _includeSubtitles, value =>
        {
            if (_subtitleCheckBox.IsChecked != value)
            {
                _subtitleCheckBox.IsChecked = value;
            }
        }));
        body.Children.Add(BindCheck(palette, "YouTube 影片網址含清單時，也列出整份播放清單", _downloadPlaylist, value =>
        {
            if (_playlistCheckBox.IsChecked != value)
            {
                _playlistCheckBox.IsChecked = value;
            }
        }));

        body.Children.Add(SectionLabel("Cookies", palette));
        var cookies = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        cookies.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(_cookiesFilePath) ? "未設定" : IoPath.GetFileName(_cookiesFilePath),
            Foreground = string.IsNullOrEmpty(_cookiesFilePath) ? palette.Gray : palette.Primary,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var importCookies = GhostButton(palette, "匯入", () => ChooseCookiesFileAsync(this, new RoutedEventArgs()));
        Grid.SetColumn(importCookies, 1);
        cookies.Children.Add(importCookies);
        var clearCookies = GhostButton(palette, "清除", () => _cookiesClearButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
        Grid.SetColumn(clearCookies, 2);
        cookies.Children.Add(clearCookies);
        body.Children.Add(cookies);

        if (ToolLocator.FindExecutable("yt-dlp") is not null)
        {
            var update = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            var notice = _ytDlpUpdateResult is { } result
                ? UpdateNotice(palette, result.Message, result.Success)
                : SectionLabel("下載工具", palette);
            notice.VerticalAlignment = VerticalAlignment.Center;
            update.Children.Add(notice);
            var button = YtDlpUpdateButton(palette);
            Grid.SetColumn(button, 1);
            update.Children.Add(button);
            body.Children.Add(update);
        }

        body.Children.Add(SectionLabel("搜尋 YouTube / Bilibili", palette));
        var search = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        _shellSearchBox = new TextBox
        {
            Text = _shellSearchDraft,
            PlaceholderText = "搜尋影片標題",
            Background = palette.Background,
            BorderBrush = palette.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Foreground = palette.Primary,
            CaretBrush = palette.Accent,
            Padding = new Thickness(12, 8),
            FontSize = 14,
            MinHeight = 40
        };
        _shellSearchBox.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter)
            {
                return;
            }

            e.Handled = true;
            await RunShellSearchAsync();
        };
        search.Children.Add(_shellSearchBox);
        var searchButton = GhostButton(palette, "搜尋", () => _ = RunShellSearchAsync());
        searchButton.IsEnabled = !_updatingYtDlp;
        searchButton.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(searchButton, 1);
        search.Children.Add(searchButton);
        body.Children.Add(search);

        if (_recentSearches.Count > 0)
        {
            var chips = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var entry in _recentSearches.Take(8))
            {
                var captured = entry;
                var chip = GhostButton(palette, captured.Query, () =>
                {
                    _shellSearchDraft = captured.Query;
                    if (_shellSearchBox is not null)
                    {
                        _shellSearchBox.Text = captured.Query;
                    }

                    _ = RunShellSearchAsync();
                });
                chip.Margin = new Thickness(0, 0, 6, 6);
                chips.Children.Add(chip);
            }

            body.Children.Add(chips);
        }

        var status = _shellSearching ? "搜尋中…" : _searchStatusText.Text;
        if (!string.IsNullOrWhiteSpace(status))
        {
            body.Children.Add(new TextBlock
            {
                Text = status,
                Foreground = palette.Gray,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });
        }

        if (_searchResults.Count > 0)
        {
            var results = new StackPanel { Spacing = 6 };
            foreach (var item in _searchResults.Take(8))
            {
                var captured = item;
                var meta = $"{captured.Platform}  ·  {FormatDuration(captured.DurationSeconds)}";
                results.Children.Add(ClickLine(palette, captured.Title, meta, () => _ = UseSearchResultAsync(captured)));
            }

            body.Children.Add(new ScrollViewer
            {
                Content = results,
                MaxHeight = 220,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
        }

        _shellStatusLine = new TextBlock
        {
            Foreground = palette.Gray,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        body.Children.Add(_shellStatusLine);
        page.Children.Add(SurfaceCard(palette, body));
    }

    private Control BuildToolBanner(ShellPalette palette)
    {
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(new TextBlock
        {
            Text = "還差轉檔工具",
            Foreground = palette.Primary,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold
        });
        stack.Children.Add(new TextBlock
        {
            Text = "這台電腦需要 yt-dlp 和 ffmpeg，裝好之後就能開始。",
            Foreground = palette.Gray,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap
        });
        var os = ToolSetupGuide.CurrentOs;
        var command = ToolSetupGuide.GetInstallCommand(os, os == "osx" && ToolSetupGuide.HasHomebrew());
        stack.Children.Add(new TextBlock
        {
            Text = command,
            Foreground = palette.Gray,
            FontFamily = MonoFont(),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        });
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        if (ToolSetupGuide.SupportsOneClickInstall(os))
        {
            var install = GhostButton(palette, "一鍵安裝", LaunchToolInstaller);
            install.IsEnabled = _toolInstallation == null && !_updatingYtDlp;
            buttons.Children.Add(install);
            if (_installationStatus != null)
                stack.Children.Add(UpdateNotice(palette, _installationStatus, _toolInstallation != null));
        }

        buttons.Children.Add(GhostButton(palette, "複製指令", () => _ = CopyInstallCommandAsync()));
        buttons.Children.Add(GhostButton(palette, "重新檢查", () => RefreshToolSetup()));
        stack.Children.Add(buttons);
        return SurfaceCard(palette, stack);
    }

    private void OnShellKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.T && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            CycleShellTheme();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.OemComma
            && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
            && _shellPhase is not (ShellPhase.Probing or ShellPhase.Downloading))
        {
            ShowSettings();
            e.Handled = true;
            return;
        }

        switch (_shellPhase)
        {
            case ShellPhase.Input when e.Key == Key.Enter && _shellUrlBox?.IsFocused == true:
                if (e.KeyModifiers == KeyModifiers.Shift)
                    _shellUrlBox.SelectedText = Environment.NewLine;
                else
                    _ = SubmitShellUrlAsync();
                e.Handled = true;
                break;
            case ShellPhase.Input when e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.None && _shellUrlBox?.IsFocused == true
                && !string.IsNullOrEmpty(_shellClipboardUrl)
                && string.IsNullOrWhiteSpace(_shellUrlBox?.Text):
                AcceptClipboardUrl();
                e.Handled = true;
                break;
            case ShellPhase.Input when e.Key == Key.Up && CanRecallUrl():
                RecallUrl(1);
                e.Handled = true;
                break;
            case ShellPhase.Input when e.Key == Key.Up
                && string.IsNullOrWhiteSpace(_shellUrlBox?.Text)
                && HasCompletedDownloads():
                ShowHistory();
                e.Handled = true;
                break;
            case ShellPhase.Input when e.Key == Key.Down && _shellRecallIndex >= 0:
                RecallUrl(-1);
                e.Handled = true;
                break;
            case ShellPhase.Playlist when e.Key == Key.Escape:
                BackToPlaylist(_playlist?.Parent);
                e.Handled = true;
                break;
            case ShellPhase.Picking:
                HandlePickingKey(e);
                break;
            case ShellPhase.Probing or ShellPhase.Downloading when e.Key == Key.Escape:
                CancelShellActivity();
                e.Handled = true;
                break;
            case ShellPhase.Done when e.Key == Key.Enter && e.Source is not Button:
                ShowInput(clear: true);
                e.Handled = true;
                break;
            case ShellPhase.Error when e.Key == Key.Enter && e.Source is not Button:
                ShowInput(clear: false);
                e.Handled = true;
                break;
            case ShellPhase.Done or ShellPhase.Error or ShellPhase.History or ShellPhase.Settings
                when e.Key == Key.Escape:
                ShowInput(clear: false);
                e.Handled = true;
                break;
        }
    }

    private void HandlePickingKey(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (e.Key is Key.Up or Key.K)
        {
            MoveFormat(-1);
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Down or Key.J)
        {
            MoveFormat(1);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && e.Source is not Button)
        {
            e.Handled = true;
            _ = DownloadCurrentChoiceAsync();
            return;
        }

        if (e.Key == Key.Escape)
        {
            BackToPlaylist(_playlist);
            e.Handled = true;
            return;
        }

        var index = e.Key switch
        {
            Key.D1 or Key.NumPad1 => 0,
            Key.D2 or Key.NumPad2 => 1,
            Key.D3 or Key.NumPad3 => 2,
            Key.D4 or Key.NumPad4 => 3,
            Key.D5 or Key.NumPad5 => 4,
            Key.D6 or Key.NumPad6 => 5,
            Key.D7 or Key.NumPad7 => 6,
            Key.D8 or Key.NumPad8 => 7,
            Key.D9 or Key.NumPad9 => 8,
            _ => -1
        };
        if (index >= 0 && index < _formatChoices.Count)
        {
            SelectFormat(index);
            e.Handled = true;
        }
    }

    private async Task SubmitShellUrlAsync()
    {
        if (_updatingYtDlp)
        {
            ShowInput(clear: false);
            return;
        }

        if (_shellUrlBox is not null)
        {
            _shellDraft = _shellUrlBox.Text ?? "";
        }

        var urls = ExtractHttpUrls(_shellDraft, _downloadPlaylist);
        if (urls.Length == 0)
        {
            _shellWarning = "這看起來不是連結 — 請貼上完整網址";
            _shellPhase = ShellPhase.Input;
            RenderShell();
            return;
        }

        _shellWarning = null;
        _offerYtDlpUpdate = false;
        _ytDlpUpdateResult = null;
        _shellFailures.Clear();
        _shellBatchSummary = null;
        _urlBox.Text = string.Join(Environment.NewLine, urls);
        _formatChoices = [];
        _playlist = null;
        _playlistStatus = null;
        if (urls.Any(url => PlaylistSource.Parse(url) != null))
        {
            await LoadPlaylistsAsync(urls.Select(url => new PlaylistItem(url, url)).ToArray());
            return;
        }
        // Search and history buttons promise a preview, not an immediate download.
        var preset = _shellPhase == ShellPhase.Input ? _formatPreset : FormatPreset.ChooseLater;
        var generation = ++_probeGeneration;
        _shellPhase = ShellPhase.Probing;
        RenderShell();
        try
        {
            await ParseUrlCoreAsync();
        }
        catch (Exception ex)
        {
            if (generation != _probeGeneration)
            {
                return;
            }

            ReportParseError("第 1 筆", null, urls[0], ex.Message);
            RenderShell();
            return;
        }

        if (generation != _probeGeneration)
        {
            return;
        }

        // A failed preview of the first URL must not hide the result of every other URL.
        var batch = urls.Length > 1 && !urls.Any(IsYouTubeChannelUrl);
        if (_parsedInfo is null && !batch)
        {
            ReportParseError("第 1 筆", null, urls[0],
                FirstNonEmpty(_parseErrorText.Text, _statusText.Text, "無法讀取這個連結。"));
        }
        else
        {
            RememberShellUrl(string.Join(Environment.NewLine, urls));
            if (_formatChoices.Count == 0)
            {
                _formatChoices = FormatChoiceBuilder.Fallback();
            }

            if (_parsedInfo?.IsChannel != true &&
                FormatChoiceBuilder.PresetChoice(preset, urls.Length == 1 ? _formatChoices : null) is { } choice)
            {
                await DownloadChoiceAsync(choice);
                return;
            }

            _formatIndex = 0;
            _formatHover = -1;
            _shellPhase = ShellPhase.Picking;
        }

        RenderShell();
    }

    private void ReportParseError(string number, string? title, string url, string reason)
    {
        _shellFailures.Clear();
        _shellBatchSummary = null;
        _shellFailures.Add(new(number, title, url, "解析", reason));
        _history.RecordFailure(_shellFailures[^1]);
        _shellError = "無法讀取連結";
        _shellPhase = ShellPhase.Error;
    }

    private Task DownloadCurrentChoiceAsync() =>
        _formatIndex < 0 || _formatIndex >= _formatChoices.Count
            ? Task.CompletedTask
            : DownloadChoiceAsync(_formatChoices[_formatIndex]);

    private async Task DownloadChoiceAsync(FormatChoiceBuilder.Choice choice)
    {
        if (_shellPhase == ShellPhase.Downloading || _conversionTokenSource is not null)
            return;

        _shellDownloadLabel = choice.Label;
        _shellPercent = 0;
        _shellSpeed = "";
        _shellEta = "";
        _shellProcessing = false;
        _shellCancelRequested = false;
        _shellBatchPosition = null;
        _shellBatchSummary = null;
        _shellDoneItems = [];
        _shellFailures.Clear();
        if (choice.Kind == "audio")
        {
            SetOutputFormat("MP3");
        }
        else
        {
            _mp4Quality = string.IsNullOrEmpty(choice.Quality) ? "1080P" : choice.Quality;
            SetOutputFormat("MP4");
        }

        _shellPhase = ShellPhase.Downloading;
        _offerYtDlpUpdate = false;
        RenderShell();
        var items = await ConvertOrCancelCoreAsync(_playlist?.Selected);
        if (_shellPhase != ShellPhase.Downloading)
        {
            return;
        }

        if (_shellCancelRequested)
        {
            _shellCancelRequested = false;
            ShowInput(clear: false);
            return;
        }

        if (items.Count == 0)
        {
            _shellError = FirstNonEmpty(_statusText.Text, "無法開始下載。");
            _shellPhase = ShellPhase.Error;
            RenderShell();
            return;
        }

        // Keep this run in input order, independent of the bounded, newest-first history.
        _shellDoneItems = items;
        var item = items[0];
        var completed = items.Count(entry => entry.State == DownloadState.Completed);
        if (items.Count > 1)
        {
            _shellBatchSummary = $"已完成 {completed} / {items.Count} 支影片";
            if (_shellFailures.Count > 0)
                _shellBatchSummary += $"，{_shellFailures.Count} 支失敗";
        }
        if (completed > 0)
        {
            _shellDonePath = items.Count > 1 || string.IsNullOrWhiteSpace(item.OutputPath) ? _outputBox.Text : item.OutputPath;
            _shellPhase = ShellPhase.Done;
        }
        else if (_shellFailures.Count == 0 && item.State == DownloadState.Cancelled)
        {
            ShowInput(clear: false);
            return;
        }
        else
        {
            _offerYtDlpUpdate = _shellFailures.Any(failure => failure.OfferUpdate);
            _shellError = _shellBatchSummary ?? "下載或轉換失敗";
            _shellPhase = ShellPhase.Error;
        }

        RenderShell();
    }

    private async Task RunShellSearchAsync()
    {
        if (_shellSearching || _updatingYtDlp)
        {
            return;
        }

        var query = (_shellSearchBox?.Text ?? _shellSearchDraft).Trim();
        _shellSearchDraft = query;
        _searchBox.Text = query;
        _searchPlatform = "both";
        _shellSearching = true;
        if (_shellStatusLine is not null)
        {
            _shellStatusLine.Text = "搜尋中…";
        }

        try
        {
            await SearchVideosCoreAsync();
        }
        finally
        {
            _shellSearching = false;
        }

        if (_shellPhase == ShellPhase.Settings)
        {
            RenderShell();
        }
    }

    private async Task UseSearchResultAsync(SearchVideoResult item)
    {
        _shellDraft = item.Url;
        _shellWarning = null;
        await SubmitShellUrlAsync();
    }

    private async Task RefreshClipboardHintAsync()
    {
        if (_shellPhase != ShellPhase.Input || _shellHintText is null || !string.IsNullOrEmpty(_shellWarning))
        {
            return;
        }

        var url = await ReadClipboardUrlsAsync();

        if (_shellPhase != ShellPhase.Input || _shellHintText is null || !string.IsNullOrEmpty(_shellWarning))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(_shellUrlBox?.Text))
        {
            _shellClipboardUrl = null;
            return;
        }

        _shellClipboardUrl = url;
        if (string.IsNullOrEmpty(url))
        {
            return;
        }

        _shellHintText.Text = "剪貼簿裡有網址，可以按 Tab 貼上";
        _shellHintText.Foreground = CurrentPalette().Gray;
        _shellHintText.IsVisible = true;
    }

    private async Task CopyInstallCommandAsync()
    {
        var os = ToolSetupGuide.CurrentOs;
        var command = ToolSetupGuide.GetInstallCommand(os, os == "osx" && ToolSetupGuide.HasHomebrew());
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
            {
                SetStatus("複製失敗，請手動選取指令");
                return;
            }

            await clipboard.SetTextAsync(command);
            SetStatus("已複製安裝指令，請貼到終端機執行");
        }
        catch (Exception ex)
        {
            SetStatus("複製失敗，請手動選取指令");
            AppendLog(ex.Message);
        }
    }

    private void AcceptClipboardUrl()
    {
        if (_shellUrlBox is null || string.IsNullOrEmpty(_shellClipboardUrl))
        {
            return;
        }

        _shellRecallSilent = true;
        var draft = _shellUrlBox.Text?.TrimEnd();
        _shellUrlBox.Text = string.IsNullOrEmpty(draft) ? _shellClipboardUrl : draft + Environment.NewLine + _shellClipboardUrl;
        _shellWarning = null;
        _shellRecallIndex = -1;
        _shellUrlBox.Focus();
        _shellUrlBox.CaretIndex = _shellUrlBox.Text?.Length ?? 0;
        _shellRecallSilent = false;
        _shellDraft = _shellUrlBox.Text ?? "";
        _shellClipboardUrl = null;
        if (_shellHintText is not null)
        {
            _shellHintText.Text = "已貼上剪貼簿的網址";
            _shellHintText.Foreground = CurrentPalette().Gray;
            _shellHintText.IsVisible = true;
        }
    }

    private void ShowInput(bool clear)
    {
        if (clear)
        {
            _shellDraft = "";
            _shellWarning = null;
            _shellRecallIndex = -1;
        }

        _shellError = null;
        _shellFailures.Clear();
        _shellDoneItems = [];
        _playlist = null;
        _shellPhase = ShellPhase.Input;
        RenderShell();
    }

    private void ShowHistory()
    {
        if (_history.Error == null) _history.Refresh();
        _shellPhase = ShellPhase.History;
        RenderShell();
    }

    private void ShowSettings()
    {
        _shellPhase = ShellPhase.Settings;
        RenderShell();
    }

    private void CancelShellActivity()
    {
        if (_shellPhase == ShellPhase.Probing)
        {
            _probeGeneration++;
            CancelUrlParse();
            _playlistStatus = null;
            BackToPlaylist(_playlist);
            return;
        }

        if (_shellPhase == ShellPhase.Downloading)
        {
            _shellCancelRequested = true;
            _conversionTokenSource?.Cancel();
        }
    }

    private void MoveFormat(int delta)
    {
        if (_formatChoices.Count == 0)
        {
            return;
        }

        SelectFormat((_formatIndex + delta + _formatChoices.Count) % _formatChoices.Count);
    }

    private void SelectFormat(int index)
    {
        _formatIndex = index;
        if (_formatCards.Any(card => card.Root.IsFocused))
        {
            _formatCards[_formatIndex].Root.Focus();
        }
        _formatCards[_formatIndex].Root.BringIntoView();
        PaintFormatRows();
    }

    private bool CanRecallUrl()
    {
        if (_shellUrlHistory.Count == 0 || _shellUrlBox is null)
        {
            return false;
        }

        var text = _shellUrlBox.Text ?? "";
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        return _shellRecallIndex >= 0
            && _shellRecallIndex < _shellUrlHistory.Count
            && string.Equals(text, _shellUrlHistory[_shellRecallIndex], StringComparison.Ordinal);
    }

    private void RecallUrl(int delta)
    {
        if (_shellUrlBox is null || _shellUrlHistory.Count == 0)
        {
            return;
        }

        if (delta < 0 && _shellRecallIndex <= 0)
        {
            _shellRecallIndex = -1;
            _shellRecallSilent = true;
            _shellUrlBox.Text = "";
            _shellRecallSilent = false;
            _shellDraft = "";
            return;
        }

        if (_shellRecallIndex < 0)
        {
            _shellRecallIndex = 0;
        }
        else
        {
            _shellRecallIndex = Math.Clamp(_shellRecallIndex + delta, 0, _shellUrlHistory.Count - 1);
        }

        _shellRecallSilent = true;
        _shellUrlBox.Text = _shellUrlHistory[_shellRecallIndex];
        _shellUrlBox.CaretIndex = _shellUrlBox.Text?.Length ?? 0;
        _shellRecallSilent = false;
        _shellDraft = _shellUrlBox.Text ?? "";
    }

    private void RememberShellUrl(string url)
    {
        _history.Remember(url);
        _shellRecallIndex = -1;
    }

    private bool HasCompletedDownloads() =>
        _history.Results.Any(result => result.OutputPath != null);

    private string BuildVideoMeta(ParsedVideoInfo? info)
    {
        if (info is null)
        {
            return "▸ 影片";
        }

        var parts = new List<string> { DescribePlatform(info) };
        var duration = FormatDuration(info.DurationSeconds);
        if (duration != "-")
        {
            parts.Add(duration);
        }

        if (!string.IsNullOrWhiteSpace(info.ChannelName))
        {
            parts.Add(info.ChannelName);
        }

        return "▸  " + string.Join("  ·  ", parts);
    }

    private string DescribePlatform(ParsedVideoInfo info)
    {
        var url = string.IsNullOrWhiteSpace(info.WebpageUrl) ? info.Url : info.WebpageUrl;
        if (IsBilibiliVideoUrl(url) || (info.ExtractorKey?.Contains("bili", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return "Bilibili";
        }

        if (YoutubeDownloadPolicy.IsYouTubeUrl(url)
            || (info.ExtractorKey?.Contains("youtube", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return "YouTube";
        }

        return string.IsNullOrWhiteSpace(info.ExtractorKey) ? "影片" : info.ExtractorKey;
    }

    private void OpenFinishedFile()
    {
        if (string.IsNullOrWhiteSpace(_shellDonePath))
        {
            return;
        }

        if (File.Exists(_shellDonePath))
        {
            OpenMediaFile(_shellDonePath, _outputFormat);
            return;
        }

        if (Directory.Exists(_shellDonePath))
        {
            OpenOutputFolder(_shellDonePath);
        }
    }

    private Bitmap? CachedPreview(string url) =>
        _shellPreviewUrl == url ? _shellPreviewBitmap : _playlistThumbnails.GetValueOrDefault(url);

    private Control? BuildPreviewImage(ShellPalette palette, string? url, string mediaUrl)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var cached = CachedPreview(url);
        var image = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Source = cached
        };
        _shellPreviewFrame = new Border
        {
            Height = FormatPreviewHeight(cached?.PixelSize),
            Margin = new Thickness(0, 0, 0, 12),
            CornerRadius = new CornerRadius(18),
            ClipToBounds = true,
            Background = palette.Track,
            Child = image
        };
        if (cached == null)
            _ = LoadShellPreviewAsync(url, mediaUrl, image);
        return _shellPreviewFrame;
    }

    internal static double FormatPreviewHeight(PixelSize? pixels)
    {
        if (pixels is not { Width: > 0, Height: > 0 } size)
            return Math.Round(StageWidth * 9 / 16);
        return Math.Clamp(Math.Round(StageWidth * size.Height / size.Width), 120, 420);
    }

    private double MaxClientHeight()
    {
        var screen = Screens?.ScreenFromWindow(this) ?? Screens?.Primary;
        if (screen is null)
        {
            return 860;
        }

        // Height is the client area. The macOS title bar sits outside it.
        return Math.Max(MinHeight, screen.WorkingArea.Height / screen.Scaling - 64);
    }

    private void FitWindowToContent(Control root)
    {
        if (_fittingWindow)
        {
            return;
        }

        var limit = MaxClientHeight();
        var width = Math.Max(Width, MinWidth);
        double Measure()
        {
            root.Measure(new Size(width, double.PositiveInfinity));
            return Math.Ceiling(root.DesiredSize.Height);
        }

        var desired = Measure();
        if (_shellPreviewFrame is not null && desired > limit)
        {
            var next = _shellPreviewFrame.Height - (desired - limit) - 4;
            if (next < 72)
            {
                _shellPreviewFrame.IsVisible = false;
                _shellPreviewFrame.Height = 0;
                _shellPreviewFrame.Margin = new Thickness(0);
            }
            else
            {
                _shellPreviewFrame.Height = next;
            }

            desired = Measure();
        }

        var target = Math.Clamp(Math.Max(desired + 2, 700), MinHeight, limit);
        _fittingWindow = true;
        try
        {
            if (Math.Abs(Height - target) > 1)
            {
                Height = target;
            }

            var screen = Screens?.ScreenFromWindow(this) ?? Screens?.Primary;
            if (screen is not null)
            {
                var area = screen.WorkingArea;
                var scale = screen.Scaling;
                var bottom = Position.Y + (Height + 58) * scale;
                var overflow = bottom - (area.Y + area.Height);
                if (overflow > 0)
                {
                    Position = new PixelPoint(
                        Position.X,
                        Math.Max(area.Y, Position.Y - (int)Math.Ceiling(overflow)));
                }
            }
        }
        finally
        {
            _fittingWindow = false;
        }
    }

    private async Task LoadShellPreviewAsync(string url, string mediaUrl, Image image)
    {
        var version = Interlocked.Increment(ref _shellPreviewVersion);
        try
        {
            var referer = YoutubeDownloadPolicy.IsBilibiliUrl(mediaUrl)
                ? "https://www.bilibili.com/"
                : null;
            var bytes = await AppHttp.GetBytesAsync(url, referer);
            if (version != _shellPreviewVersion)
            {
                return;
            }

            using var ms = new MemoryStream(bytes);
            var bitmap = new Bitmap(ms);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (version != _shellPreviewVersion)
                {
                    bitmap.Dispose();
                    return;
                }

                _shellPreviewBitmap?.Dispose();
                _shellPreviewBitmap = bitmap;
                _shellPreviewUrl = url;
                image.Source = bitmap;
                if (_shellPreviewFrame is not null)
                {
                    _shellPreviewFrame.IsVisible = true;
                    _shellPreviewFrame.Height = FormatPreviewHeight(bitmap.PixelSize);
                }

                if (_shellLayoutRoot is not null)
                {
                    FitWindowToContent(_shellLayoutRoot);
                }
            });
        }
        catch (Exception ex)
        {
            if (version == _shellPreviewVersion)
            {
                AppendLog($"縮圖載入失敗: {ex.Message}");
            }
        }
    }

    private static Border AccessBadge(ShellPalette palette, string label) => new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        Background = palette.Soft,
        BorderBrush = palette.Warn,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(10, 4),
        Child = new TextBlock
        {
            Text = label,
            Foreground = palette.Warn,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold
        }
    };

    private void NotifyShellProgress(double percent, string speed, TimeSpan? eta)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_shellProcessing || _shellPhase != ShellPhase.Downloading)
            {
                return;
            }

            _shellPercent = percent;
            _shellSpeed = speed;
            _shellEta = eta is { } remaining ? DownloadProgress.FormatEta(remaining) : "";
            try
            {
                if (_shellProgressBar is not null)
                {
                    _shellProgressBar.Value = percent;
                }

                if (_shellProgressPercent is not null)
                {
                    _shellProgressPercent.Text = $"{percent:0}%";
                }

                if (_shellProgressMeta is not null)
                {
                    _shellProgressMeta.Text = BuildProgressMetaText();
                }
            }
            catch
            {
                // The window can close while yt-dlp is still writing progress.
            }
        });
    }

    /// <summary>Speed and estimated remaining time under the progress bar.</summary>
    private string BuildProgressMetaText()
    {
        if (_shellProcessing)
        {
            return "正在合併或轉檔…";
        }

        if (_shellPercent <= 0)
        {
            return "準備下載…";
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(_shellSpeed))
        {
            parts.Add(_shellSpeed);
        }

        if (!string.IsNullOrWhiteSpace(_shellEta))
        {
            parts.Add($"剩餘 {_shellEta}");
        }

        return parts.Count > 0 ? string.Join("   ", parts) : "下載中…";
    }

    private void NotifyShellProcessing()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_shellPhase != ShellPhase.Downloading)
            {
                return;
            }

            _shellProcessing = true;
            try
            {
                if (_shellProgressBar is not null)
                {
                    _shellProgressBar.Value = 100;
                }

                if (_shellProgressMeta is not null)
                {
                    _shellProgressMeta.Text = "處理中…";
                }
            }
            catch
            {
                // Ignore UI races after the window closes.
            }
        });
    }

    private void OnShellToolStateChanged(bool changed)
    {
        if (!changed || _shellCenter is null || _shellRendering || _shellPhase != ShellPhase.Input)
        {
            return;
        }

        RenderShell();
    }

    private void RefreshShellChrome()
    {
        if (_shellCenter is null)
        {
            return;
        }

        if (_shellPhase is ShellPhase.Settings or ShellPhase.Input or ShellPhase.History)
        {
            RenderShell();
        }
    }

    private void LogoClicked()
    {
        if (_shellPhase is ShellPhase.Probing or ShellPhase.Downloading)
        {
            CancelShellActivity();
            return;
        }

        if (_shellPhase != ShellPhase.Input)
        {
            ShowInput(clear: false);
        }
    }

    private Control BuildAppBar(ShellPalette palette)
    {
        var bar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            MaxWidth = StageWidth,
            ColumnSpacing = 8
        };
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 9,
            VerticalAlignment = VerticalAlignment.Center
        };
        brand.Children.Add(CreateAppIconView(32, 7));
        brand.Children.Add(new TextBlock
        {
            Text = PlatformCopy.ProductName,
            Foreground = palette.Primary,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        var home = new Button
        {
            Content = brand,
            Padding = new Thickness(2, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        home.Click += (_, _) => LogoClicked();
        Avalonia.Automation.AutomationProperties.SetName(home,
            _shellPhase is ShellPhase.Probing or ShellPhase.Downloading ? "取消目前作業" : $"{PlatformCopy.ProductName} 首頁");
        bar.Children.Add(home);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center
        };
        Button NavButton(string label, string icon, Action action)
        {
            var button = GhostButton(palette, label, action);
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            content.Children.Add(VectorIcon((icon, null), palette.Gray, 16));
            content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            button.Content = content;
            button.Padding = new Thickness(8, 7);
            button.BorderThickness = new Thickness(0);
            Avalonia.Automation.AutomationProperties.SetName(button, label);
            return button;
        }
        var settingsIcon = "M3,8 H8 M14,8 H21 M11,5 A3,3 0 1 1 11,11 A3,3 0 1 1 11,5 Z M3,16 H11 M17,16 H21 M14,13 A3,3 0 1 1 14,19 A3,3 0 1 1 14,13 Z";
        if (_shellPhase is ShellPhase.Probing or ShellPhase.Downloading)
        {
            actions.Children.Add(NavButton("取消", "M6,6 L18,18 M18,6 L6,18", CancelShellActivity));
        }
        else if (_shellPhase is ShellPhase.History or ShellPhase.Settings or ShellPhase.Playlist or ShellPhase.Picking or ShellPhase.Done or ShellPhase.Error)
        {
            actions.Children.Add(NavButton("回首頁", "M10,5 L3,12 L10,19 M4,12 H21", () => ShowInput(clear: false)));
            if (_shellPhase != ShellPhase.Settings)
            {
                actions.Children.Add(NavButton("設定", settingsIcon, ShowSettings));
            }
        }
        else
        {
            actions.Children.Add(NavButton("紀錄", "M3,5 V10 H8 M3.5,10 A8.5,8.5 0 1 1 4,16 M12,7 V12 L16,14", ShowHistory));
            actions.Children.Add(NavButton("設定", settingsIcon, ShowSettings));
        }

        var themeButton = GhostButton(palette, ThemeLabel(), CycleShellTheme);
        themeButton.Background = palette.Soft;
        ToolTip.SetTip(themeButton, "切換淺色、深色或跟隨系統");
        actions.Children.Add(themeButton);
        Grid.SetColumn(actions, 1);
        bar.Children.Add(actions);
        bar.SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Width < 520;
            Grid.SetColumnSpan(home, compact ? 2 : 1);
            Grid.SetColumn(actions, compact ? 0 : 1);
            Grid.SetColumnSpan(actions, compact ? 2 : 1);
            Grid.SetRow(actions, compact ? 1 : 0);
            actions.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        };

        return new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 12),
            Child = bar
        };
    }

    private async Task<string?> ReadClipboardUrlsAsync()
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
                return null;
            var urls = ExtractHttpUrls(await clipboard.TryGetTextAsync(), _downloadPlaylist);
            return urls.Length == 0 ? null : string.Join(Environment.NewLine, urls);
        }
        catch
        {
            return null;
        }
    }

    private async Task PasteClipboardIntoUrlAsync()
    {
        var box = _shellUrlBox;
        var url = await ReadClipboardUrlsAsync();
        if (box is null || box != _shellUrlBox)
            return;

        if (string.IsNullOrEmpty(url))
        {
            _shellWarning = "剪貼簿裡沒有可用的網址";
            _shellPhase = ShellPhase.Input;
            RenderShell();
            return;
        }

        _shellClipboardUrl = url;
        AcceptClipboardUrl();
    }

    private Button PrimaryButton(ShellPalette palette, string text, Action onClick, bool enabled = true)
    {
        var button = new Button
        {
            Content = text,
            IsEnabled = enabled,
            Opacity = enabled ? 1 : 0.45,
            Foreground = palette.ButtonText,
            Background = palette.ButtonFill,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(22, 12),
            MinHeight = 46,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        button.Click += (_, _) => onClick();
        return button;
    }

    private static Control SurfaceCard(ShellPalette palette, Control child) => new Border
    {
        Background = palette.Surface,
        BorderBrush = palette.Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12),
        Padding = new Thickness(22, 20),
        Child = child
    };

    private static Control BuildInputBanner(ShellPalette palette)
    {
        var copy = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(new TextBlock
        {
            Text = "影音轉換工作台",
            FontSize = 32,
            FontWeight = FontWeight.Bold,
            Foreground = palette.Primary,
            TextWrapping = TextWrapping.Wrap
        });
        copy.Children.Add(new TextBlock
        {
            Text = "將 YouTube 或 Bilibili 連結轉成 MP4 影片或 MP3 音訊。",
            FontSize = 15,
            Foreground = palette.Gray,
            TextWrapping = TextWrapping.Wrap
        });

        var diagram = new Viewbox
        {
            MaxWidth = 272,
            HorizontalAlignment = HorizontalAlignment.Right,
            IsHitTestVisible = false,
            Child = new MediaSignalDiagram(palette.GridLine, palette.Accent, palette.Signal, palette.Surface)
            {
                Width = 272,
                Height = 132
            }
        };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("3*,2*"),
            ColumnSpacing = 12,
            MinHeight = 108
        };
        grid.Children.Add(copy);
        Grid.SetColumn(diagram, 1);
        grid.Children.Add(diagram);
        grid.SizeChanged += (_, e) =>
        {
            var wide = e.NewSize.Width >= 495;
            diagram.IsVisible = wide;
            Grid.SetColumnSpan(copy, wide ? 1 : 2);
        };
        return new Border
        {
            Background = palette.Soft,
            BorderBrush = palette.GridLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(24, 12),
            Child = grid
        };
    }

    private Control BuildOutputLocation(ShellPalette palette)
    {
        var path = _outputBox.Text ?? "";
        var details = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        details.Children.Add(SectionLabel("輸出資料夾", palette));
        details.Children.Add(new TextBlock
        {
            Text = ShortenHome(path),
            Foreground = palette.Primary,
            FontSize = 14,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        ToolTip.SetTip(details, path);
        var folderIcon = VectorIcon(("M3,7 V5 H10 L12,7 H21 V19 H3 Z", null), palette.Accent, 20);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12 };
        grid.Children.Add(folderIcon);
        Grid.SetColumn(details, 1);
        grid.Children.Add(details);
        var change = GhostButton(palette, "變更", () => ChooseFolderAsync(this, new RoutedEventArgs()));
        Grid.SetColumn(change, 2);
        grid.Children.Add(change);
        return new Border { Padding = new Thickness(10, 4), Child = grid };
    }

    private static TextBlock Eyebrow(string text, ShellPalette palette) => new()
    {
        Text = text,
        Foreground = palette.Accent,
        FontSize = 12,
        FontWeight = FontWeight.SemiBold
    };

    private static string FriendlyChoiceLabel(string label)
    {
        if (label.Contains("僅音訊", StringComparison.Ordinal) || label.Contains("mp3", StringComparison.OrdinalIgnoreCase))
        {
            var size = SizeFromLabel(label);
            return string.IsNullOrEmpty(size) ? "只要聲音 · MP3" : $"只要聲音 · {size}";
        }

        var height = label.Split('·', StringSplitOptions.TrimEntries).FirstOrDefault() ?? label;
        var bytes = SizeFromLabel(label);
        return string.IsNullOrEmpty(bytes) ? $"MP4 · {height}" : $"MP4 · {height} · {bytes}";
    }

    private static Control Gap(double height) => new Border { Height = height, Width = 1 };

    private static TextBlock CenterText(string text, IBrush foreground, double size, FontWeight weight, double maxWidth = 640) =>
        new()
        {
            Text = text,
            Foreground = foreground,
            FontSize = size,
            FontWeight = weight,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = maxWidth
        };

    private static TextBlock SectionLabel(string text, ShellPalette palette) => new()
    {
        Text = text,
        Foreground = palette.Gray,
        FontSize = 12,
        Margin = new Thickness(0, 4, 0, 0)
    };

    private static FontFamily MonoFont() => new(PlatformCopy.MonoFontFamily);

    private Button GhostButton(ShellPalette palette, string text, Action onClick)
    {
        var button = new Button
        {
            Content = text,
            Foreground = palette.Primary,
            Background = palette.Surface,
            BorderBrush = palette.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(11, 7),
            FontSize = 13,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        button.Click += (_, _) => onClick();
        return button;
    }

    private CheckBox BindCheck(ShellPalette palette, string label, bool value, Action<bool> onChanged)
    {
        var box = new CheckBox
        {
            Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
            IsChecked = value,
            Foreground = palette.Primary,
            FontSize = 14
        };
        box.IsCheckedChanged += (_, _) => onChanged(box.IsChecked == true);
        return box;
    }

    private Control ClickLine(ShellPalette palette, string title, string meta, Action onClick,
        CoverArt? cover = null)
    {
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = palette.Primary,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrWhiteSpace(meta))
        {
            stack.Children.Add(new TextBlock
            {
                Text = meta,
                Foreground = palette.Gray,
                FontSize = 12,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        var row = new Button
        {
            Background = palette.Background,
            BorderBrush = palette.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = WithResultThumbnail(stack, cover)
        };
        Avalonia.Automation.AutomationProperties.SetName(row, title);
        row.Click += (_, _) => onClick();
        return row;
    }

    private static string ShortenHome(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "";
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home) && path.StartsWith(home, StringComparison.Ordinal))
        {
            return "~" + path[home.Length..];
        }

        return path;
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..(max - 1)] + "…";

    private static string TruncateMiddle(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var head = Math.Max(1, (max - 1) / 2);
        var tail = Math.Max(1, max - 1 - head);
        return text[..head] + "…" + text[^tail..];
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return "";
    }
}
