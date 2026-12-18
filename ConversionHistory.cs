using System.Text.Json;

namespace YoutubeOrBilibiliMP3Converter;

internal sealed class ConversionHistory
{
    internal sealed record Result(DateTimeOffset Time, string Format, string? OutputPath, DownloadFailure? Failure,
        string? ThumbnailUrl = null);
    private sealed record Snapshot(List<Result> Results, List<string> Links);

    private static readonly JsonSerializerOptions JsonOptions = new() { IgnoreReadOnlyProperties = true };
    private readonly string _path;
    private Snapshot _data = new([], []);
    public IReadOnlyList<Result> Results => _data.Results;
    public IReadOnlyList<string> Links => _data.Links;
    public string? Error { get; private set; }

    public ConversionHistory(string? path = null)
    {
        _path = path ?? Path.Combine(AppSettings.SettingsDirectory, "history.json");
        Refresh();
    }

    public bool Refresh()
    {
        try
        {
            var data = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(_path));
            if (data?.Results == null || data.Links == null)
                throw new JsonException();
            _data = new(data.Results.Where(IsValid).Take(100).ToList(),
                data.Links.Where(link => !string.IsNullOrWhiteSpace(link)).Take(20).ToList());
            Error = null;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            _data = new([], []);
            Error = e is JsonException ? "紀錄檔已損壞，下一筆轉換將重新建立紀錄。" : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = "無法讀取轉換紀錄，請檢查資料夾的權限。";
            return false;
        }
        return true;
    }

    private static bool IsValid(Result? result)
    {
        if (result?.Failure is { } failure)
            return !string.IsNullOrWhiteSpace(failure.Url) && !string.IsNullOrWhiteSpace(failure.Reason);
        return result?.OutputPath is { } path && Path.IsPathFullyQualified(path) &&
            Path.GetExtension(path).ToLowerInvariant() is ".mp3" or ".mp4" or ".mkv" or ".webm" or ".m4a";
    }

    public void Remember(string link) => Update(data =>
    {
        data.Links.RemoveAll(item => item == link);
        data.Links.Insert(0, link);
        if (data.Links.Count > 20) data.Links.RemoveAt(20);
    });

    public void RecordSuccess(string path, string format, string? thumbnailUrl = null) =>
        Add(new(DateTimeOffset.Now, format, path, null, thumbnailUrl));
    public void RecordFailure(DownloadFailure failure, string? thumbnailUrl = null) =>
        Add(new(DateTimeOffset.Now, failure.Format, null, failure, thumbnailUrl));

    private void Add(Result result) => Update(data =>
    {
        data.Results.Insert(0, result);
        if (data.Results.Count > 100) data.Results.RemoveAt(100);
    });

    public void Clear() => Update(data =>
    {
        data.Results.Clear();
        data.Links.Clear();
    });

    private void Update(Action<Snapshot> change)
    {
        var temp = $"{_path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            // Start from the latest snapshot so a second window cannot undo a clear.
            using var guard = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            if (!Refresh()) return;
            var next = new Snapshot([..Results], [..Links]);
            change(next);
            var options = new FileStreamOptions { Access = FileAccess.Write, Mode = FileMode.CreateNew };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var file = new FileStream(temp, options))
                JsonSerializer.Serialize(file, next, JsonOptions);
            File.Move(temp, _path, overwrite: true);
            _data = next;
            Error = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = "無法儲存轉換紀錄，請檢查磁碟空間和資料夾權限後再試。";
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
