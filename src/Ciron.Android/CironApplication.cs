using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Ciron.UI;

namespace Ciron.Android;

[Application]
public class CironApplication : AvaloniaAndroidApplication<App>
{
    protected CironApplication(nint javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        => base.CustomizeAppBuilder(builder).WithInterFont();
}
