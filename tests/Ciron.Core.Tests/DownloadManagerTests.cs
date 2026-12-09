using System.Net;
using System.Net.Http;
using System.Text;
using Ciron.Core.Downloads;


namespace Ciron.Core.Tests;

/// <summary>Downloads go through the tunnel, fail closed without it, and warn before opening an installer (RF-NAV-08).</summary>
public class DownloadManagerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ciron-dl-" + Guid.NewGuid().ToString("N"));

    private sealed class StubHandler(byte[] body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public List<string> Schemes { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Schemes.Add(request.RequestUri!.Scheme);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
        }
    }

    private DownloadManager Manager(out StubHandler handler, byte[]? body = null, bool tunnel = true)
    {
        var stub = new StubHandler(body ?? Encoding.UTF8.GetBytes("contenido"));
        handler = stub;
        var captured = stub;
        return new DownloadManager(() => tunnel ? new HttpClient(captured) : null, _dir);
    }

    [Theory]
    [InlineData("app.apk", DownloadKind.Installer)]
    [InlineData("setup.exe", DownloadKind.Installer)]
    [InlineData("paquete.deb", DownloadKind.Installer)]
    [InlineData("foto.jpg", DownloadKind.File)]
    [InlineData("informe.pdf", DownloadKind.File)]
    public void Installers_are_recognised(string name, DownloadKind kind)
        => Assert.Equal(kind, DownloadManager.Classify(name));

    [Fact]
    public async Task A_normal_file_downloads_through_the_tunnel_and_can_be_opened()
    {
        var manager = Manager(out var handler, Encoding.UTF8.GetBytes("hola mundo"));
        var item = await manager.StartAsync(new Uri("https://descargas.example/doc.pdf"), "doc.pdf", TestContext.Current.CancellationToken);

        Assert.Equal(DownloadState.Completed, item.State);
        Assert.Equal(DownloadKind.File, item.Kind);
        Assert.True(item.CanOpen); // A normal file opens without a warning.
        Assert.False(item.NeedsWarning);
        Assert.Equal("descargas.example", item.Host);
        Assert.Equal(1, handler.Calls);
        Assert.Equal("hola mundo", await File.ReadAllTextAsync(item.Path!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_installer_is_downloaded_but_not_openable_until_the_warning_is_accepted()
    {
        // RF-NAV-08: the warning comes before opening a .apk.
        var manager = Manager(out _, Encoding.UTF8.GetBytes("APK"));
        var item = await manager.StartAsync(new Uri("https://descargas.example/ciron.apk"), "ciron.apk", TestContext.Current.CancellationToken);

        Assert.Equal(DownloadState.Completed, item.State);
        Assert.Equal(DownloadKind.Installer, item.Kind);
        Assert.True(item.NeedsWarning);
        Assert.False(item.CanOpen);

        manager.AcceptWarning(item);
        Assert.False(item.NeedsWarning);
        Assert.True(item.CanOpen);
    }

    [Fact]
    public async Task Without_the_shield_nothing_is_downloaded()
    {
        // Rule 2/3: no tunnel, no download, and no fall back to a direct connection.
        var manager = Manager(out var handler, tunnel: false);
        var item = await manager.StartAsync(new Uri("https://descargas.example/doc.pdf"), "doc.pdf", TestContext.Current.CancellationToken);

        Assert.Equal(DownloadState.Blocked, item.State);
        Assert.Equal(DownloadBlock.ShieldInactive, item.Block);
        Assert.NotNull(item.Problem);
        Assert.Equal(0, handler.Calls);
        Assert.Null(item.Path);
    }

    [Fact]
    public async Task An_http_download_is_refused()
    {
        var manager = Manager(out var handler);
        var item = await manager.StartAsync(new Uri("http://descargas.example/doc.pdf"), "doc.pdf", TestContext.Current.CancellationToken);

        Assert.Equal(DownloadState.Blocked, item.State);
        Assert.Equal(DownloadBlock.NotHttps, item.Block);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task A_malicious_name_cannot_escape_the_downloads_folder()
    {
        var manager = Manager(out _, Encoding.UTF8.GetBytes("x"));
        var item = await manager.StartAsync(new Uri("https://descargas.example/x"), "../../etc/passwd", TestContext.Current.CancellationToken);

        Assert.Equal(DownloadState.Completed, item.State);
        Assert.Equal("passwd", item.Name);
        Assert.Equal(_dir, Path.GetDirectoryName(item.Path));
    }

    [Fact]
    public async Task The_list_keeps_the_most_recent_first_and_clears()
    {
        var manager = Manager(out _, Encoding.UTF8.GetBytes("x"));
        await manager.StartAsync(new Uri("https://a.example/1.pdf"), "1.pdf", TestContext.Current.CancellationToken);
        await manager.StartAsync(new Uri("https://b.example/2.pdf"), "2.pdf", TestContext.Current.CancellationToken);

        Assert.Equal(["2.pdf", "1.pdf"], manager.Items.Select(i => i.Name));
        manager.Clear();
        Assert.Empty(manager.Items);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }
}
