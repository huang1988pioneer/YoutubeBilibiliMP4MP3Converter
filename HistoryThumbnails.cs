using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace YoutubeOrBilibiliMP3Converter;

public sealed partial class MainWindow
{
    internal static readonly Size ResultThumbnailSize = new(88, 50);
    private readonly SemaphoreSlim _thumbnailReaders = new(3);
    private readonly List<Bitmap> _resultBitmaps = [];
    private readonly Dictionary<string, Bitmap> _downloadThumbnails = new(StringComparer.Ordinal);
    private CancellationTokenSource? _thumbnailLoading;

    private Control WithResultThumbnail(Control text, CoverArt? result,
        VerticalAlignment alignment = VerticalAlignment.Center)
    {
        if (result == null) return text;
        var image = new Image { Stretch = Stretch.UniformToFill };
        var frame = new Border
        {
            Width = ResultThumbnailSize.Width, Height = ResultThumbnailSize.Height, CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = alignment,
            ClipToBounds = true, IsVisible = false, Child = image
        };
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        content.Children.Add(frame);
        Grid.SetColumn(text, 1);
        text.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(text);
        if (result.ThumbnailUrl is { } url &&
            (CachedPreview(url) ?? _downloadThumbnails.GetValueOrDefault(url)) is { } cached)
        {
            image.Source = cached;
            frame.IsVisible = true;
            return content;
        }
        _thumbnailLoading ??= new CancellationTokenSource();
        _ = LoadResultThumbnailAsync(result, frame, image, _thumbnailLoading.Token);
        return content;
    }

    private async Task LoadResultThumbnailAsync(CoverArt result, Border frame, Image image,
        CancellationToken token)
    {
        try
        {
            await _thumbnailReaders.WaitAsync(token);
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                var bytes = await Task.Run(() => result.ReadAsync(deadline.Token), deadline.Token);
                if (bytes == null || token.IsCancellationRequested) return;
                using var stream = new MemoryStream(bytes);
                var bitmap = Bitmap.DecodeToWidth(stream, 192);
                // Reuse the small progress image on completion, even if the URL expires.
                if (_shellPhase != ShellPhase.Downloading || result.ThumbnailUrl is not { } url ||
                    !_downloadThumbnails.TryAdd(url, bitmap))
                    _resultBitmaps.Add(bitmap);
                image.Source = bitmap;
                frame.IsVisible = true;
            }
            finally
            {
                _thumbnailReaders.Release();
            }
        }
        catch (Exception)
        {
            // Missing files, unavailable artwork and cancelled reads leave the original text row intact.
        }
    }

    private void ClearResultThumbnails(bool keepDownloads = false)
    {
        _thumbnailLoading?.Cancel();
        _thumbnailLoading?.Dispose();
        _thumbnailLoading = null;
        foreach (var bitmap in _resultBitmaps) bitmap.Dispose();
        _resultBitmaps.Clear();
        if (!keepDownloads)
        {
            foreach (var bitmap in _downloadThumbnails.Values) bitmap.Dispose();
            _downloadThumbnails.Clear();
        }
    }
}
