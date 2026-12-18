using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace YoutubeOrBilibiliMP3Converter;

public sealed partial class MainWindow
{
    private readonly SemaphoreSlim _historyReaders = new(3);
    private readonly List<Bitmap> _historyBitmaps = [];
    private CancellationTokenSource? _historyLoading;

    private Control WithHistoryThumbnail(Control text, ConversionHistory.Result? result)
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
        _historyLoading ??= new CancellationTokenSource();
        _ = LoadHistoryThumbnailAsync(result, frame, image, _historyLoading.Token);
        return content;
    }

    private async Task LoadHistoryThumbnailAsync(ConversionHistory.Result result, Border frame, Image image,
        CancellationToken token)
    {
        try
        {
            await _historyReaders.WaitAsync(token);
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                var bytes = await Task.Run(() => CoverArt.ReadHistoryAsync(result, deadline.Token), deadline.Token);
                if (bytes == null || token.IsCancellationRequested) return;
                using var stream = new MemoryStream(bytes);
                var bitmap = Bitmap.DecodeToWidth(stream, 192);
                _historyBitmaps.Add(bitmap);
                image.Source = bitmap;
                frame.IsVisible = true;
            }
            finally
            {
                _historyReaders.Release();
            }
        }
        catch (Exception)
        {
            // Missing files, unavailable artwork and cancelled reads leave the original text row intact.
        }
    }

    private void ClearHistoryThumbnails()
    {
        _historyLoading?.Cancel();
        _historyLoading?.Dispose();
        _historyLoading = null;
        foreach (var bitmap in _historyBitmaps) bitmap.Dispose();
        _historyBitmaps.Clear();
    }
}
