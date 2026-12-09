using System.Globalization;
using System.Text;
using Ciron.Shield.Signing;

namespace Ciron.Shield.Trackers;

/// <summary>Where the signed list is published and the key that must have signed it.</summary>
/// <param name="ListUri">https address of the list; its signature is at the same address plus ".sig" (base64).</param>
/// <param name="PublicKey">Ed25519 public key (32 bytes) of the project.</param>
public sealed record ListUpdateOptions(Uri? ListUri, byte[]? PublicKey)
{
    public static ListUpdateOptions NotConfigured { get; } = new(null, null);

    public bool IsConfigured
        => ListUri is { IsAbsoluteUri: true } && ListUri.Scheme == Uri.UriSchemeHttps
           && PublicKey is { Length: Ed25519Verifier.PublicKeyLength };
}

public enum ListUpdateOutcome
{
    /// <summary>No address or key was configured: only the built-in list is used.</summary>
    NotConfigured,
    NotDue,
    Updated,
    InvalidSignature,
    Stale,
    NoTunnel,
    NetworkError,
}

public sealed record ListUpdateRecord(DateTimeOffset When, ListUpdateOutcome Outcome, string? Version);

/// <summary>
/// Weekly update of the tracker list through the Shield's tunnel, accepted only with a valid
/// Ed25519 signature (RF-ESC-17, RI-COM-03, CLAUDE.md rule 8). A list with a bad signature, or
/// older than the one in use, is rejected and the current list stays. The stored copy is
/// verified again every time it is loaded. The log records date, result and version, never an address.
/// </summary>
public sealed class TrackerListUpdater
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(7);

    private const int MaxListBytes = 20 * 1024 * 1024;
    private const string ListFile = "trackers.txt";
    private const string SignatureFile = "trackers.txt.sig";
    private const string LogFile = "updates.log";

    private readonly TrackerShield _shield;
    private readonly TrackerList _builtIn;
    private readonly ListUpdateOptions _options;
    private readonly string _directory;
    private readonly Func<HttpClient?> _tunnelHttp;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _running = new(1, 1);
    private string? _storedVersion;

    public TrackerListUpdater(
        TrackerShield shield,
        TrackerList builtIn,
        ListUpdateOptions options,
        string directory,
        Func<HttpClient?> tunnelHttp,
        TimeProvider? time = null)
    {
        _shield = shield;
        _builtIn = builtIn;
        _options = options;
        _directory = directory;
        _tunnelHttp = tunnelHttp;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The update log, oldest first.</summary>
    public IReadOnlyList<ListUpdateRecord> History => ReadLog();

    /// <summary>
    /// Loads the list stored by an earlier update, if its signature is still valid. A stored copy
    /// that fails verification is deleted and the built-in list is used alone.
    /// </summary>
    public bool LoadStored()
    {
        var listPath = Path.Combine(_directory, ListFile);
        var signaturePath = Path.Combine(_directory, SignatureFile);
        if (!_options.IsConfigured || !File.Exists(listPath) || !File.Exists(signaturePath))
        {
            return false;
        }

        var bytes = File.ReadAllBytes(listPath);
        var signature = Ed25519Verifier.ParseBase64(File.ReadAllText(signaturePath), Ed25519Verifier.SignatureLength);
        if (signature is null || !Ed25519Verifier.Verify(_options.PublicKey, bytes, signature))
        {
            File.Delete(listPath);
            File.Delete(signaturePath);
            return false;
        }

        Apply(bytes);
        return true;
    }

    /// <summary>Updates when the last successful update is a week old or more.</summary>
    public Task<ListUpdateRecord> UpdateIfDueAsync(CancellationToken cancellationToken = default)
    {
        var last = ReadLog().LastOrDefault(r => r.Outcome == ListUpdateOutcome.Updated);
        return last is not null && _time.GetUtcNow() - last.When < Interval
            ? Task.FromResult(new ListUpdateRecord(_time.GetUtcNow(), ListUpdateOutcome.NotDue, _storedVersion))
            : UpdateNowAsync(cancellationToken);
    }

    public async Task<ListUpdateRecord> UpdateNowAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.IsConfigured)
        {
            return new ListUpdateRecord(_time.GetUtcNow(), ListUpdateOutcome.NotConfigured, null);
        }

        await _running.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Record(await DownloadAndVerifyAsync(cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            _running.Release();
        }
    }

    private async Task<ListUpdateOutcome> DownloadAndVerifyAsync(CancellationToken cancellationToken)
    {
        using var http = _tunnelHttp();
        if (http is null)
        {
            return ListUpdateOutcome.NoTunnel; // Never downloaded outside the tunnel.
        }

        byte[] bytes;
        string signatureText;
        try
        {
            bytes = await GetLimitedAsync(http, _options.ListUri!, cancellationToken).ConfigureAwait(false);
            signatureText = Encoding.ASCII.GetString(
                await GetLimitedAsync(http, new Uri(_options.ListUri!.AbsoluteUri + ".sig"), cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
                                   || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return ListUpdateOutcome.NetworkError;
        }

        var signature = Ed25519Verifier.ParseBase64(signatureText, Ed25519Verifier.SignatureLength);
        if (signature is null || !Ed25519Verifier.Verify(_options.PublicKey, bytes, signature))
        {
            return ListUpdateOutcome.InvalidSignature;
        }

        // A validly signed but older list would undo protections (rollback): keep the newer one.
        var version = TrackerList.Parse(Encoding.UTF8.GetString(bytes)).Version;
        if (_storedVersion is not null && string.CompareOrdinal(version, _storedVersion) < 0)
        {
            return ListUpdateOutcome.Stale;
        }

        Directory.CreateDirectory(_directory);
        File.WriteAllBytes(Path.Combine(_directory, ListFile), bytes);
        File.WriteAllText(Path.Combine(_directory, SignatureFile), Convert.ToBase64String(signature));
        Apply(bytes);
        return ListUpdateOutcome.Updated;
    }

    private void Apply(byte[] bytes)
    {
        var downloaded = TrackerList.Parse(Encoding.UTF8.GetString(bytes));
        _storedVersion = downloaded.Version;
        _shield.List = _builtIn.Union(downloaded);
    }

    private static async Task<byte[]> GetLimitedAsync(HttpClient http, Uri uri, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxListBytes)
            {
                throw new InvalidDataException("List too large.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private ListUpdateRecord Record(ListUpdateOutcome outcome)
    {
        var record = new ListUpdateRecord(_time.GetUtcNow(), outcome, _storedVersion);
        try
        {
            Directory.CreateDirectory(_directory);
            File.AppendAllText(
                Path.Combine(_directory, LogFile),
                string.Create(CultureInfo.InvariantCulture, $"{record.When:O};{record.Outcome};{record.Version}\n"));
        }
        catch (IOException)
        {
            // The log is informative; a full disk must not undo a verified update.
        }

        return record;
    }

    private List<ListUpdateRecord> ReadLog()
    {
        var path = Path.Combine(_directory, LogFile);
        var records = new List<ListUpdateRecord>();
        if (!File.Exists(path))
        {
            return records;
        }

        foreach (var line in File.ReadLines(path))
        {
            var parts = line.Split(';');
            if (parts.Length == 3
                && DateTimeOffset.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)
                && Enum.TryParse<ListUpdateOutcome>(parts[1], out var outcome))
            {
                records.Add(new ListUpdateRecord(when, outcome, parts[2].Length == 0 ? null : parts[2]));
            }
        }

        return records;
    }
}
