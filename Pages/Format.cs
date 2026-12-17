using System.Globalization;

namespace ZCL.Pages;

public static class Fmt
{
    public static string Time(long ts)
    {
        if (ts <= 0) return "从未启动";
        var time = DateTimeOffset.FromUnixTimeMilliseconds(ts).ToLocalTime();
        return time.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
    }

    public static string Date(string? iso)
    {
        if (string.IsNullOrEmpty(iso)) return "";
        if (!DateTimeOffset.TryParse(iso, out var time)) return "";
        return time.ToLocalTime().ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
    }

    public static string Size(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = { "B", "KB", "MB", "GB" };
        double value = bytes;
        var index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index += 1;
        }
        return index == 0 || value >= 10
            ? $"{Math.Round(value)} {units[index]}"
            : $"{value:F1} {units[index]}";
    }
}
