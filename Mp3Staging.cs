namespace YoutubeOrBilibiliMP3Converter;

// yt-dlp may reuse an existing same-named MP4 as the audio source and then
// delete it after extraction. Only expose this job's own files to that step.
internal sealed class Mp3Staging : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("converter-audio-");
    public string Folder => _directory.FullName;

    public IEnumerable<string> CompletedFiles() =>
        Directory.EnumerateFiles(Folder, "*.mp3", SearchOption.TopDirectoryOnly).ToArray();

    public static string Publish(string source, string destination, bool subtitles)
    {
        var name = Path.GetFileNameWithoutExtension(source);
        var stem = Path.Combine(destination, name);
        for (var number = 2; File.Exists(stem + ".mp3") ||
             (subtitles && (File.Exists(stem + ".srt") || File.Exists(stem + ".lrc"))); number++)
            stem = Path.Combine(destination, $"{name} ({number})");

        File.Move(source, stem + ".mp3");
        return stem + ".mp3";
    }

    public void Dispose()
    {
        try { _directory.Delete(recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
