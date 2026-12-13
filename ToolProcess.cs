using System.Diagnostics;

namespace YoutubeOrBilibiliMP3Converter;

internal static class ToolProcess
{
    public static ProcessStartInfo Create(string path, params string[] arguments)
    {
        var info = new ProcessStartInfo(path)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return info;
    }

    internal static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        ProcessStartInfo startInfo, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("無法啟動外部工具。");
        using var registration = token.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // The process already exited.
            }
        });
        var output = process.StandardOutput.ReadToEndAsync(token);
        var error = process.StandardError.ReadToEndAsync(token);
        await Task.WhenAll(output, error, process.WaitForExitAsync(token)).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return (process.ExitCode, await output, await error);
    }
}
