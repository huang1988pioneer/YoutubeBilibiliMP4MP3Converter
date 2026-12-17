using System.Diagnostics;
using System.Runtime.InteropServices;

namespace YoutubeOrBilibiliMP3Converter;

/// <summary>
/// Platform-specific instructions for installing the external tools (yt-dlp + ffmpeg).
/// Kept free of UI code so the copy can be regression-tested.
/// </summary>
internal static class ToolSetupGuide
{
    public const string HomebrewInstallCommand =
        "/bin/bash -c \"$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)\"";

    private static readonly string[] HomebrewPaths = ["/opt/homebrew/bin/brew", "/usr/local/bin/brew"];

    public static string CurrentOs =>
        RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
            ? "osx"
            : RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? "windows"
                : "linux";

    public static bool HasHomebrew() =>
        HomebrewPaths.Any(File.Exists) || ToolLocator.FindExecutable("brew") is not null;

    /// <summary>One line the user can paste into a terminal.</summary>
    public static string GetInstallCommand(string os, bool hasHomebrew) =>
        os switch
        {
            "windows" => "winget install yt-dlp.yt-dlp Gyan.FFmpeg",
            "osx" when hasHomebrew => "brew install yt-dlp ffmpeg",
            "osx" => $"{HomebrewInstallCommand} && brew install yt-dlp ffmpeg",
            _ => "sudo apt install yt-dlp ffmpeg"
        };

    public static bool SupportsOneClickInstall(string os) =>
        os == "windows" || (os == "osx" && HasHomebrew());

    public static ProcessStartInfo CreateInstaller(string os) => os switch
    {
        "windows" => ToolProcess.Create("winget.exe", "install", "yt-dlp.yt-dlp", "Gyan.FFmpeg",
            "--silent", "--disable-interactivity"),
        "osx" => ToolProcess.Create(ToolLocator.FindExecutable("brew") ?? "brew", "install", "yt-dlp", "ffmpeg"),
        _ => throw new PlatformNotSupportedException()
    };

    public static string[] GetSteps(string os, bool hasHomebrew) =>
        os == "windows" || (os == "osx" && hasHomebrew)
            ? ["按「一鍵安裝」，在此等待安裝結果。", "安裝完成後會自動重新檢查工具。"]
            : ["請先安裝配套工具，完成後按「重新檢查」。"];
}
