using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace YoutubeOrBilibiliMP3Converter;

/// <summary>
/// Cover pictures for the playlist rows. A row shows the picture the source
/// provides and keeps the app icon when the source has none, so every row
/// still carries an image.
/// </summary>
public sealed partial class MainWindow
{
    private readonly Dictionary<string, Bitmap?> _playlistThumbnails = new(StringComparer.Ordinal);
    private readonly HashSet<string> _playlistThumbnailRequests = new(StringComparer.Ordinal);
    private bool _playlistThumbnailsBound;

    /// <summary>The cover of one row, with the app icon while the picture loads.</summary>
    private Control BuildPlaylistThumbnail(PlaylistItem item, ShellPalette palette)
    {
        var frame = new Border
        {
            Width = 96,
            Height = 54,
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Background = palette.Track,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        frame.Child = CreateAppIconView(40, 9);
        BindPlaylistThumbnailCleanup();
        if (!string.IsNullOrWhiteSpace(item.ThumbnailUrl))
            _ = LoadPlaylistThumbnailAsync(item.ThumbnailUrl, frame);
        return frame;
    }

    private async Task LoadPlaylistThumbnailAsync(string url, Border frame)
    {
        if (_playlistThumbnails.TryGetValue(url, out var cached))
        {
            if (cached is not null)
                await Dispatcher.UIThread.InvokeAsync(() => ApplyPlaylistThumbnail(frame, cached));
            return;
        }

        if (!_playlistThumbnailRequests.Add(url))
            return;

        try
        {
            var referer = YoutubeDownloadPolicy.IsYouTubeUrl(url) ? null : "https://www.bilibili.com/";
            var bytes = await AppHttp.GetBytesAsync(url, referer);
            using var ms = new MemoryStream(bytes);
            var bitmap = new Bitmap(ms);
            _playlistThumbnails[url] = bitmap;
            await Dispatcher.UIThread.InvokeAsync(() => ApplyPlaylistThumbnail(frame, bitmap));
        }
        catch
        {
            // The cover is optional; the app icon stays in its place.
            _playlistThumbnails[url] = null;
        }
        finally
        {
            _playlistThumbnailRequests.Remove(url);
        }
    }

    private static void ApplyPlaylistThumbnail(Border frame, Bitmap bitmap)
    {
        frame.Child = new Image
        {
            Source = bitmap,
            Stretch = Stretch.UniformToFill,
            Width = 96,
            Height = 54
        };
    }

    private void BindPlaylistThumbnailCleanup()
    {
        if (_playlistThumbnailsBound)
            return;
        _playlistThumbnailsBound = true;
        Closing += (_, _) => DisposePlaylistThumbnails();
    }

    private void DisposePlaylistThumbnails()
    {
        foreach (var bitmap in _playlistThumbnails.Values)
            bitmap?.Dispose();
        _playlistThumbnails.Clear();
    }
}
