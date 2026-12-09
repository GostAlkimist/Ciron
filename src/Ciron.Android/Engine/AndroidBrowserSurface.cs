using Android.Content;
using Android.Runtime;
using Android.Views;
using Android.Widget;
using Avalonia.Android;
using Avalonia.Platform;
using Avalonia.Threading;
using Ciron.Core.Tabs;
using Ciron.UI.Platform;

namespace Ciron.Android.Engine;

/// <summary>
/// The native area where the active tab is shown. Avalonia hosts its container; the surface puts
/// the active tab's WebView inside and swaps it when the active tab changes. The UI only ever
/// receives the opaque container handle (RES-02).
/// </summary>
public sealed class AndroidBrowserSurface : IBrowserSurface
{
    private readonly TabService _tabs;
    private FrameLayout? _container;
    private Context? _context;

    public AndroidBrowserSurface(TabService tabs)
    {
        _tabs = tabs;
        _tabs.ActiveChanged += (_, _) => Dispatcher.UIThread.Post(ShowActiveTab);
    }

    public IPlatformHandle Attach(IPlatformHandle parent)
    {
        _context = (parent as AndroidViewControlHandle)?.View.Context ?? global::Android.App.Application.Context;

        // Throw-away container: Avalonia disposes it with the handle; the WebViews survive.
        _container = new FrameLayout(_context);
        ShowActiveTab();
        return new AndroidViewControlHandle(_container);
    }

    public void Detach(IPlatformHandle handle)
    {
        if (handle is not AndroidViewControlHandle { View: ViewGroup container })
        {
            return;
        }

        container.RemoveAllViews();
        if (_container is not null && JNIEnv.IsSameObject(_container.Handle, container.Handle))
        {
            _container = null;
        }
    }

    private void ShowActiveTab()
    {
        if (_container is null || _context is null)
        {
            return;
        }

        _container.RemoveAllViews();
        if (_tabs.Active?.Engine is not AndroidWebViewEngine engine)
        {
            return;
        }

        var view = engine.GetOrCreateView(_context);
        (view.Parent as ViewGroup)?.RemoveView(view);
        _container.AddView(view, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
    }
}
