using System.Diagnostics;

namespace YoutubeOrBilibiliMP3Converter;

internal static class YtDlpUpdater
{
    // WinGet reports "no applicable update" as a nonzero exit code.
    private const int NoApplicableUpdate = unchecked((int)0x8A15002B);

    internal static ProcessStartInfo CreateCommand(string os, string ytDlpPath)
    {
        if (os == "osx")
        {
            // Follow the active yt-dlp link so an Intel and an Apple Silicon
            // Homebrew installation can coexist without updating the wrong one.
            var target = File.ResolveLinkTarget(ytDlpPath, returnFinalTarget: true)?.FullName ?? ytDlpPath;
            var cellar = target.IndexOf("/Cellar/yt-dlp/", StringComparison.Ordinal);
            if (cellar > 0)
            {
                var brew = Path.Combine(target[..cellar], "bin", "brew");
                var command = ToolProcess.Create(brew, "upgrade", "yt-dlp");
                ToolLocator.PrependToPath(command.Environment, brew);
                command.Environment["HOMEBREW_NO_INSTALL_CLEANUP"] = "1";
                command.Environment["HOMEBREW_NO_INSTALLED_DEPENDENTS_CHECK"] = "1";
                return command;
            }
        }

        if (os == "windows" && ytDlpPath.Contains(@"\WinGet\", StringComparison.OrdinalIgnoreCase))
        {
            return ToolProcess.Create("winget.exe", "upgrade", "--id", "yt-dlp.yt-dlp",
                "--exact", "--source", "winget", "--disable-interactivity");
        }

        // Standalone yt-dlp can update itself. Package-managed builds that don't
        // support this will direct the user to their original package manager.
        return ToolProcess.Create(ytDlpPath, "--ignore-config", "-U");
    }

    internal static string ManualUpdateHint(ProcessStartInfo command) =>
        Path.GetFileName(command.FileName) switch
        {
            "brew" => "請在終端機執行 brew upgrade yt-dlp。",
            "winget.exe" => "請在終端機執行 winget upgrade yt-dlp.yt-dlp。",
            _ => "請使用原本的安裝方式更新 yt-dlp。"
        };

    public static async Task<(bool Success, string Message)> RunAsync(string ytDlpPath, CancellationToken token)
    {
        var command = CreateCommand(ToolSetupGuide.CurrentOs, ytDlpPath);
        var before = await ReadVersionAsync(ytDlpPath, token);
        int exitCode;
        try
        {
            exitCode = (await ToolProcess.RunAsync(command, token)).ExitCode;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (false, $"無法啟動更新工具。{ManualUpdateHint(command)}");
        }

        if (exitCode != 0 && !(command.FileName == "winget.exe" && exitCode == NoApplicableUpdate))
        {
            return (false, $"更新失敗（結束碼 {exitCode}）。{ManualUpdateHint(command)}");
        }

        var after = await ReadVersionAsync(ytDlpPath, token);
        if (after is null)
        {
            return (false, "無法確認更新後的 yt-dlp 版本，請檢查工具是否安裝正確。");
        }

        return (true, before switch
        {
            null => $"yt-dlp 目前版本為 {after}。",
            _ when before == after => $"yt-dlp 版本未變，目前為 {after}。",
            _ => $"yt-dlp 已從 {before} 更新至 {after}。"
        });
    }

    private static async Task<string?> ReadVersionAsync(string path, CancellationToken token)
    {
        var result = await ToolProcess.RunAsync(ToolProcess.Create(path, "--ignore-config", "--version"), token);
        return result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.Output) ? result.Output.Trim() : null;
    }
}
