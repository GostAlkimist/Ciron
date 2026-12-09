using System.Net.Http;
using Ciron.Core.Resources;

namespace Ciron.Core.Downloads;

/// <summary>What a downloaded file is, as far as the warning is concerned (RF-NAV-08).</summary>
public enum DownloadKind
{
    /// <summary>An ordinary file.</summary>
    File,

    /// <summary>An installer or executable: .apk, .exe, .deb and the like. Needs a warning before it is opened.</summary>
    Installer,
}

public enum DownloadState
{
    Downloading,
    Completed,
    Failed,

    /// <summary>Refused before it started: the Shield was not active, or the address was not https.</summary>
    Blocked,
}

/// <summary>Why a download did not complete, for the UI to react to (the text is in <see cref="DownloadItem.Problem"/>).</summary>
public enum DownloadBlock
{
    None,
    ShieldInactive,
    NotHttps,
    TooBig,
    Failed,
}

/// <summary>
/// One download. The file on disk is never opened on its own: for an <see cref="DownloadKind.Installer"/>
/// the user must confirm first (RF-NAV-08). The full address is not kept, only the host.
/// </summary>
public sealed class DownloadItem
{
    internal DownloadItem(string name, DownloadKind kind, string host)
    {
        Name = name;
        Kind = kind;
        Host = host;
    }

    public string Name { get; }

    public DownloadKind Kind { get; }

    /// <summary>Host the file came from (no path, no query).</summary>
    public string Host { get; }

    public DownloadState State { get; internal set; } = DownloadState.Downloading;

    /// <summary>Why it was blocked or failed, in the user's language.</summary>
    public string? Problem { get; internal set; }

    /// <summary>Why it was blocked or failed, as a stable value.</summary>
    public DownloadBlock Block { get; internal set; }

    /// <summary>Path on disk once finished; null otherwise.</summary>
    public string? Path { get; internal set; }

    /// <summary>Bytes written so far.</summary>
    public long Received { get; internal set; }

    /// <summary>True once the user has seen the installer warning and chose to open it anyway.</summary>
    public bool WarningAccepted { get; internal set; }

    /// <summary>An installer can be opened only after the warning is accepted (RF-NAV-08).</summary>
    public bool CanOpen => State == DownloadState.Completed && (Kind == DownloadKind.File || WarningAccepted);

    /// <summary>True while the installer warning must still be shown.</summary>
    public bool NeedsWarning => State == DownloadState.Completed && Kind == DownloadKind.Installer && !WarningAccepted;
}

/// <summary>
/// Downloads a file the page asked for, through the Shield's tunnel, and keeps the list of
/// downloads (RF-NAV-08). The transfer uses the same tunnel HTTP client as every Ciron download,
/// so it leaves like page traffic and never over http (rule 2/3). An installer (.apk, .exe, .deb…)
/// is downloaded but not opened until the user confirms the warning.
/// </summary>
public sealed class DownloadManager
{
    // Extensions that get a warning before opening (RF-NAV-08 names .apk, .exe and .deb explicitly).
    private static readonly HashSet<string> InstallerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".apk", ".exe", ".deb", ".msi", ".dmg", ".pkg", ".appimage", ".rpm",
        ".bat", ".cmd", ".com", ".scr", ".jar", ".sh", ".run", ".bin",
    };

    private const long MaxBytes = 2L * 1024 * 1024 * 1024;

    private readonly Func<HttpClient?> _tunnelHttp;
    private readonly string _directory;
    private readonly List<DownloadItem> _items = [];
    private readonly Lock _gate = new();

    /// <param name="tunnelHttp">Gives an HTTP client bound to the live tunnel, or null when the Shield is not active.</param>
    /// <param name="directory">Folder the files are written to.</param>
    public DownloadManager(Func<HttpClient?> tunnelHttp, string directory)
    {
        ArgumentNullException.ThrowIfNull(tunnelHttp);
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _tunnelHttp = tunnelHttp;
        _directory = directory;
    }

    public event EventHandler? Changed;

    public IReadOnlyList<DownloadItem> Items
    {
        get
        {
            lock (_gate)
            {
                return _items.ToArray();
            }
        }
    }

    /// <summary>Whether a file with this name would be treated as an installer (RF-NAV-08).</summary>
    public static DownloadKind Classify(string? name)
        => name is not null && InstallerExtensions.Contains(System.IO.Path.GetExtension(name)) ? DownloadKind.Installer : DownloadKind.File;

    /// <summary>
    /// Downloads <paramref name="uri"/> through the tunnel. Returns the item (also added to
    /// <see cref="Items"/>). The Shield must be active and the address https, or it fails closed.
    /// </summary>
    public async Task<DownloadItem> StartAsync(Uri uri, string? suggestedName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var name = SafeName(suggestedName, uri);
        var item = new DownloadItem(name, Classify(name), uri.IsAbsoluteUri ? uri.Host : string.Empty);
        Add(item);

        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps)
        {
            return Fail(item, DownloadState.Blocked, DownloadBlock.NotHttps, CoreStrings.Download_OnlyHttps);
        }

        var http = _tunnelHttp();
        if (http is null)
        {
            // Rule 2/3: nothing leaves while the Shield is not active. No fall back to a direct download.
            return Fail(item, DownloadState.Blocked, DownloadBlock.ShieldInactive, CoreStrings.Download_ShieldInactive);
        }

        try
        {
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is > MaxBytes)
            {
                return Fail(item, DownloadState.Failed, DownloadBlock.TooBig, CoreStrings.Download_TooBig);
            }

            Directory.CreateDirectory(_directory);
            var path = UniquePath(name);
            await using (var file = File.Create(path))
            await using (var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            {
                await CopyLimitedAsync(stream, file, item, cancellationToken).ConfigureAwait(false);
            }

            item.Path = path;
            item.State = DownloadState.Completed;
            Raise();
            return item;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
        {
            return Fail(item, DownloadState.Failed, DownloadBlock.Failed, CoreStrings.Download_Failed);
        }
    }

    /// <summary>Marks the installer warning as seen and accepted, so the file may be opened (RF-NAV-08).</summary>
    public void AcceptWarning(DownloadItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item is { State: DownloadState.Completed, Kind: DownloadKind.Installer })
        {
            item.WarningAccepted = true;
            Raise();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _items.Clear();
        }

        Raise();
    }

    private async Task CopyLimitedAsync(Stream source, Stream destination, DownloadItem item, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > MaxBytes)
            {
                throw new IOException("The download is too big.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            item.Received = total;
        }
    }

    private DownloadItem Fail(DownloadItem item, DownloadState state, DownloadBlock block, string problem)
    {
        item.State = state;
        item.Block = block;
        item.Problem = problem;
        Raise();
        return item;
    }

    private void Add(DownloadItem item)
    {
        lock (_gate)
        {
            _items.Insert(0, item);
        }

        Raise();
    }

    private void Raise() => Changed?.Invoke(this, EventArgs.Empty);

    private string UniquePath(string name)
    {
        var path = System.IO.Path.Combine(_directory, name);
        var stem = System.IO.Path.GetFileNameWithoutExtension(name);
        var extension = System.IO.Path.GetExtension(name);
        for (var n = 1; File.Exists(path); n++)
        {
            path = System.IO.Path.Combine(_directory, $"{stem} ({n}){extension}");
        }

        return path;
    }

    /// <summary>A file name that is only a name: no path, no traversal, never empty.</summary>
    private static string SafeName(string? suggested, Uri uri)
    {
        var candidate = suggested;
        if (string.IsNullOrWhiteSpace(candidate) && uri.IsAbsoluteUri)
        {
            candidate = System.IO.Path.GetFileName(uri.LocalPath);
        }

        candidate = System.IO.Path.GetFileName((candidate ?? string.Empty).Replace('\\', '/').TrimEnd('/'));
        foreach (var bad in System.IO.Path.GetInvalidFileNameChars())
        {
            candidate = candidate.Replace(bad, '_');
        }

        candidate = candidate.Trim().Trim('.');
        return string.IsNullOrEmpty(candidate) ? "descarga" : candidate;
    }
}
