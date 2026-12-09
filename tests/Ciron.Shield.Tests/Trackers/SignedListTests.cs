using System.Net;
using System.Text;
using Ciron.Shield.Signing;
using Ciron.Shield.Trackers;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace Ciron.Shield.Tests.Trackers;

/// <summary>
/// Signed list updates (RF-ESC-17, RI-COM-03, rule 8): only a valid Ed25519 signature is accepted,
/// only through the tunnel, once a week. Keys here are generated for the test and thrown away.
/// </summary>
public sealed class SignedListTests : IDisposable
{
    private static readonly Uri ListUri = new("https://listas.example/trackers.txt");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ciron-tests-" + Guid.NewGuid().ToString("N"));
    private readonly Ed25519PrivateKeyParameters _privateKey;
    private readonly byte[] _publicKey;
    private readonly TrackerShield _shield = new(TrackerList.Parse("! Version: 1\nbase.example"));
    private readonly FakeTime _time = new();
    private readonly Dictionary<string, byte[]> _server = [];
    private bool _tunnelUp = true;
    private int _requests;

    public SignedListTests()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        _privateKey = (Ed25519PrivateKeyParameters)pair.Private;
        _publicKey = ((Ed25519PublicKeyParameters)pair.Public).GetEncoded();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private byte[] Sign(byte[] data, Ed25519PrivateKeyParameters? key = null)
    {
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, key ?? _privateKey);
        signer.BlockUpdate(data, 0, data.Length);
        return signer.GenerateSignature();
    }

    private void Publish(string list, byte[]? signature = null)
    {
        var bytes = Encoding.UTF8.GetBytes(list);
        _server[ListUri.AbsoluteUri] = bytes;
        _server[ListUri.AbsoluteUri + ".sig"] = Encoding.ASCII.GetBytes(Convert.ToBase64String(signature ?? Sign(bytes)));
    }

    private TrackerListUpdater CreateUpdater(ListUpdateOptions? options = null)
        => new(
            _shield,
            TrackerList.Parse("! Version: 1\nbase.example"),
            options ?? new ListUpdateOptions(ListUri, _publicKey),
            _directory,
            () => _tunnelUp ? new HttpClient(new ServerStub(this)) : null,
            _time);

    [Fact]
    public void Verify_AcceptsOnlyTheRightKeyDataAndSignature()
    {
        var data = "lista"u8.ToArray();
        var signature = Sign(data);
        var tampered = (byte[])signature.Clone();
        tampered[10] ^= 1;

        Assert.True(Ed25519Verifier.Verify(_publicKey, data, signature));
        Assert.False(Ed25519Verifier.Verify(_publicKey, "listA"u8, signature));
        Assert.False(Ed25519Verifier.Verify(_publicKey, data, tampered));
        Assert.False(Ed25519Verifier.Verify(new byte[32], data, signature));
        Assert.False(Ed25519Verifier.Verify(_publicKey.AsSpan(0, 31), data, signature));
        Assert.False(Ed25519Verifier.Verify(_publicKey, data, signature.AsSpan(0, 63)));
    }

    [Fact]
    public async Task Update_ValidSignature_AddsTheListToTheBuiltInOne_AndLogsIt()
    {
        Publish("! Version: 2026.12.09\nnuevo.example");
        var updater = CreateUpdater();

        var record = await updater.UpdateNowAsync(Token);

        Assert.Equal(ListUpdateOutcome.Updated, record.Outcome);
        Assert.Equal("2026.12.09", record.Version);
        Assert.True(_shield.List.IsTracker("nuevo.example"));
        Assert.True(_shield.List.IsTracker("base.example"));
        Assert.Equal(ListUpdateOutcome.Updated, Assert.Single(updater.History).Outcome);
    }

    [Fact]
    public async Task Update_AlteredListOrWrongKey_IsRejectedAndTheCurrentListStays()
    {
        Publish("! Version: 2\nnuevo.example");
        _server[ListUri.AbsoluteUri] = "! Version: 2\nnuevo.example\nwikipedia.org"u8.ToArray(); // Altered after signing.
        var updater = CreateUpdater();

        var altered = await updater.UpdateNowAsync(Token);

        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var other = (Ed25519PrivateKeyParameters)generator.GenerateKeyPair().Private;
        var bytes = "! Version: 3\notro.example"u8.ToArray();
        Publish("! Version: 3\notro.example", Sign(bytes, other));
        var wrongKey = await updater.UpdateNowAsync(Token);

        Assert.Equal(ListUpdateOutcome.InvalidSignature, altered.Outcome);
        Assert.Equal(ListUpdateOutcome.InvalidSignature, wrongKey.Outcome);
        Assert.False(_shield.List.IsTracker("wikipedia.org"));
        Assert.False(_shield.List.IsTracker("otro.example"));
        Assert.False(File.Exists(Path.Combine(_directory, "trackers.txt")));
    }

    [Fact]
    public async Task Update_OlderSignedList_IsRejectedAsStale()
    {
        var updater = CreateUpdater();
        Publish("! Version: 2026.12.09\nnuevo.example");
        await updater.UpdateNowAsync(Token);
        Publish("! Version: 2026.11.01\nviejo.example");

        var record = await updater.UpdateNowAsync(Token);

        Assert.Equal(ListUpdateOutcome.Stale, record.Outcome);
        Assert.True(_shield.List.IsTracker("nuevo.example"));
        Assert.False(_shield.List.IsTracker("viejo.example"));
    }

    [Fact]
    public async Task UpdateIfDue_RunsOnceAWeek()
    {
        Publish("! Version: 2\nnuevo.example");
        var updater = CreateUpdater();

        var first = await updater.UpdateIfDueAsync(Token);
        _time.Advance(TimeSpan.FromDays(6));
        var early = await updater.UpdateIfDueAsync(Token);
        _time.Advance(TimeSpan.FromDays(1.1));
        var weekly = await updater.UpdateIfDueAsync(Token);

        Assert.Equal(ListUpdateOutcome.Updated, first.Outcome);
        Assert.Equal(ListUpdateOutcome.NotDue, early.Outcome);
        Assert.Equal(ListUpdateOutcome.Updated, weekly.Outcome);
        Assert.Equal(4, _requests); // Two files, twice.
    }

    [Fact]
    public async Task Update_WithoutTunnel_DownloadsNothing()
    {
        Publish("! Version: 2\nnuevo.example");
        _tunnelUp = false;

        var record = await CreateUpdater().UpdateNowAsync(Token);

        Assert.Equal(ListUpdateOutcome.NoTunnel, record.Outcome);
        Assert.Equal(0, _requests);
    }

    [Fact]
    public async Task Update_NotConfigured_DoesNothing()
    {
        var record = await CreateUpdater(ListUpdateOptions.NotConfigured).UpdateNowAsync(Token);

        Assert.Equal(ListUpdateOutcome.NotConfigured, record.Outcome);
        Assert.Equal(0, _requests);
        Assert.False(new ListUpdateOptions(new Uri("http://listas.example/t.txt"), _publicKey).IsConfigured);
    }

    [Fact]
    public async Task Update_ServerError_IsANetworkError()
    {
        var record = await CreateUpdater().UpdateNowAsync(Token); // Nothing published: 404.

        Assert.Equal(ListUpdateOutcome.NetworkError, record.Outcome);
    }

    [Fact]
    public async Task LoadStored_VerifiesAgain_AndDropsATamperedCopy()
    {
        Publish("! Version: 2\nnuevo.example");
        await CreateUpdater().UpdateNowAsync(Token);

        var freshShieldUpdater = CreateUpdater();
        _shield.List = TrackerList.Parse("base.example");
        Assert.True(freshShieldUpdater.LoadStored());
        Assert.True(_shield.List.IsTracker("nuevo.example"));

        File.AppendAllText(Path.Combine(_directory, "trackers.txt"), "\nwikipedia.org");
        _shield.List = TrackerList.Parse("base.example");

        Assert.False(CreateUpdater().LoadStored());
        Assert.False(_shield.List.IsTracker("wikipedia.org"));
        Assert.False(File.Exists(Path.Combine(_directory, "trackers.txt")));
    }

    private sealed class FakeTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class ServerStub(SignedListTests owner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            owner._requests++;
            return Task.FromResult(owner._server.TryGetValue(request.RequestUri!.AbsoluteUri, out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
