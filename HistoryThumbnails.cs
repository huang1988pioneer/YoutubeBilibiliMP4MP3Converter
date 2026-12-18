using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace YoutubeOrBilibiliMP3Converter;

public sealed partial class MainWindow
{
    private readonly SemaphoreSlim _thumbnailReaders = new(3);
    private readonly List<Bitmap> _resultBitmaps = [];
    private CancellationTokenSource? _thumbnailLoading;

    private Control WithResultThumbnail(Control text, CoverArt? result)
    {
        if (result == null) return text;
        var image = new Image { Stretch = Stretch.UniformToFill };
        var frame = new Border
        {
            Width = 88, Height = 50, CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
            ClipToBounds = true, IsVisible = false, Child = image
        };
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        content.Children.Add(frame);
        Grid.SetColumn(text, 1);
        text.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(text);
        // A cached playlist or progress image is owned by its original loader.
        if (result.ThumbnailUrl is { } url && CachedPreview(url) is { } cached)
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

    private void ClearResultThumbnails()
    {
        _thumbnailLoading?.Cancel();
        _thumbnailLoading?.Dispose();
        _thumbnailLoading = null;
        foreach (var bitmap in _resultBitmaps) bitmap.Dispose();
        _resultBitmaps.Clear();
    }
}
