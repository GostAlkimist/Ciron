namespace Ciron.Core.Navigation;

/// <summary>
/// Data saver (RF-PER-05): Ciron declines to download web fonts, video and audio files and the
/// image formats that are usually heavy. The size of a file is unknown before asking for it, so
/// "heavy" is decided by type. Pages are never blocked, only what they embed.
/// </summary>
public static class DataSaverFilter
{
    private static readonly HashSet<string> Blocked = new(StringComparer.OrdinalIgnoreCase)
    {
        // Web fonts
        ".woff", ".woff2", ".ttf", ".otf", ".eot",
        // Video and audio
        ".mp4", ".m4v", ".webm", ".mov", ".avi", ".mkv", ".ogv", ".m3u8", ".mpd", ".ts", ".m4s",
        ".mp3", ".m4a", ".ogg", ".oga", ".wav", ".flac", ".aac", ".opus",
        // Heavy image formats (animations and uncompressed pictures)
        ".gif", ".apng", ".bmp", ".tif", ".tiff",
    };

    public static bool ShouldBlock(Uri uri, bool isMainFrame)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (isMainFrame)
        {
            return false;
        }

        var path = uri.AbsolutePath;
        var dot = path.LastIndexOf('.');
        return dot >= 0 && dot > path.LastIndexOf('/') && Blocked.Contains(path[dot..]);
    }
}
