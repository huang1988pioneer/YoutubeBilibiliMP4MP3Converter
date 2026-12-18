using System.Globalization;
using System.Text.RegularExpressions;

namespace YoutubeOrBilibiliMP3Converter;

/// <summary>
/// One download progress sample taken from a yt-dlp progress line.
/// </summary>
internal readonly record struct DownloadProgress(double Percent, string Speed, TimeSpan? Eta)
{
    private static readonly Regex ProgressPattern = new(
        @"\[download\]\s+(?<percent>\d+(?:\.\d+)?)%.*?at\s+(?<speed>\S+)(?:\s+ETA\s+(?<eta>[0-9:]+|Unknown))?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Parse a yt-dlp "[download] 54.3% of ~47MiB at 8.30MiB/s ETA 00:12" line.</summary>
    public static DownloadProgress? Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        var match = ProgressPattern.Match(line);
        if (!match.Success)
        {
            return null;
        }

        if (!double.TryParse(match.Groups["percent"].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var percent))
        {
            return null;
        }

        var speed = match.Groups["speed"].Value.Trim();
        TimeSpan? eta = null;
        var rawEta = match.Groups["eta"].Value.Trim();
        if (rawEta.Length > 0 && !rawEta.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
        {
            eta = ParseEta(rawEta);
        }

        return new DownloadProgress(percent, speed, eta);
    }

    /// <summary>Read a yt-dlp "MM:SS" or "H:MM:SS" remaining time.</summary>
    public static TimeSpan? ParseEta(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var parts = raw.Trim().Split(':');
        if (parts.Length is < 2 or > 3)
        {
            return null;
        }

        var numbers = new double[parts.Length];
        for (var index = 0; index < parts.Length; index++)
        {
            if (!double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture,
                    out numbers[index]))
            {
                return null;
            }
        }

        var seconds = parts.Length == 3
            ? numbers[0] * 3600 + numbers[1] * 60 + numbers[2]
            : numbers[0] * 60 + numbers[1];
        if (seconds < 0 || seconds > 86400)
        {
            return null;
        }

        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>
    /// Estimate the remaining time from the elapsed download time when yt-dlp
    /// does not report an ETA of its own.
    /// </summary>
    public static TimeSpan? EstimateEta(double percent, TimeSpan elapsed)
    {
        if (percent <= 0.5 || percent >= 100 || elapsed <= TimeSpan.Zero)
        {
            return null;
        }

        var seconds = elapsed.TotalSeconds * (100 - percent) / percent;
        if (seconds is <= 0 or > 86400)
        {
            return null;
        }

        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>Format a remaining time the way yt-dlp writes it: "MM:SS" or "H:MM:SS".</summary>
    public static string FormatEta(TimeSpan eta)
    {
        var total = (int)Math.Round(eta.TotalSeconds);
        if (total < 0)
        {
            total = 0;
        }

        var hours = total / 3600;
        var minutes = (total % 3600) / 60;
        var seconds = total % 60;
        return hours > 0
            ? $"{hours}:{minutes:00}:{seconds:00}"
            : $"{minutes:00}:{seconds:00}";
    }
}
