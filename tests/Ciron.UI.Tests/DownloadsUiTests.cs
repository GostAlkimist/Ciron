using System.Net;
using System.Threading;
using System.Net.Http;
using System.Text;
using Ciron.Core;
using Ciron.Core.Downloads;
using Ciron.Core.Navigation;
using Ciron.Shield;
using Ciron.Shield.Network;
using Ciron.Shield.Updates;
using Ciron.UI.Platform;
using Ciron.UI.ViewModels;

namespace Ciron.UI.Tests;

/// <summary>The downloads screen lists downloads and warns before opening an installer; the WebView warning carries a link (RF-NAV-08, RF-ACT-02).</summary>
public class DownloadsUiTests
{
    private sealed class OkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("x")) });
    }

    private sealed class FakeOpener : IExternalOpener
    {
        public List<Uri> Opened { get; } = [];

        public List<string> OpenedFiles { get; } = [];

        public void OpenDownload(string path, string? mimeType) => OpenedFiles.Add(path);

        public void OpenExternal(Uri uri) => Opened.Add(uri);
    }

    private static BrowserSession Session(string dir)
    {
        var network = new FakeShieldNetwork();
        var session = new BrowserSession(new FakeEngineFactory(), new ShieldController(network), new AddressBarInterpreter(SearchEngine.ProvisionalDefault))
        {
            Downloads = new DownloadManager(() => new HttpClient(new OkHandler()), dir),
        };
        network.CompleteStart();
        return session;
    }

    [Fact]
    public void An_installer_download_shows_a_warning_and_opens_only_after_it_is_accepted() => HeadlessUi.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "ciron-dlui-" + Guid.NewGuid().ToString("N"));
        var session = Session(dir);
        var opener = new FakeOpener();
        var vm = new MainViewModel(session, surface: null, externalOpener: opener);
        Assert.True(vm.HasDownloads);

        var download = session.Downloads!.StartAsync(new Uri("https://descargas.example/ciron.apk"), "ciron.apk");
        SpinWait.SpinUntil(() => { HeadlessUi.Pump(); return download.IsCompleted; }, TimeSpan.FromSeconds(10));
        vm.Downloads!.Refresh();

        var item = Assert.Single(vm.Downloads.Items);
        Assert.True(item.NeedsWarning); // RF-NAV-08: warned before it can be opened.
        Assert.False(item.CanOpen);
        item.OpenCommand.Execute(null);
        Assert.Empty(opener.OpenedFiles); // Does nothing while the warning stands.

        item.AcceptWarningCommand.Execute(null);
        Assert.True(item.CanOpen);
        item.OpenCommand.Execute(null);
        Assert.Single(opener.OpenedFiles);

        Directory.Delete(dir, recursive: true);
    });

    [Fact]
    public void Without_a_download_manager_the_screen_is_not_offered() => HeadlessUi.Run(() =>
    {
        var network = new FakeShieldNetwork();
        var session = new BrowserSession(new FakeEngineFactory(), new ShieldController(network), new AddressBarInterpreter(SearchEngine.ProvisionalDefault));
        network.CompleteStart();
        var vm = new MainViewModel(session, surface: null);
        Assert.False(vm.HasDownloads);
        Assert.Null(vm.Downloads);
    });

    [Fact]
    public void The_webview_update_warning_opens_the_update_link() => HeadlessUi.Run(() =>
    {
        var opener = new FakeOpener();
        var vm = new MainViewModel(null, surface: null, webViewAdvice: WebViewAdvice.ProxyOverrideMissing, externalOpener: opener);

        Assert.True(vm.HasWebViewUpdate);
        Assert.NotEmpty(vm.WebViewUpdateText);
        vm.UpdateWebViewCommand.Execute(null);
        Assert.Equal(WebViewAdvice.PlayStoreWebView, Assert.Single(opener.Opened));
    });

    [Fact]
    public void No_warning_when_the_webview_is_fine() => HeadlessUi.Run(() =>
    {
        var vm = new MainViewModel(null, surface: null);
        Assert.False(vm.HasWebViewUpdate);
        Assert.Empty(vm.WebViewUpdateText);
    });
}
