using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;

namespace Ciron.UI.Tests;

/// <summary>
/// One headless Avalonia application for the whole test run, on its own thread (the dispatcher
/// belongs to a single thread). Tests run their body there with <see cref="Run"/>.
/// </summary>
internal static class HeadlessUi
{
    private static readonly BlockingCollection<Action> Work = [];

    static HeadlessUi()
    {
        var ready = new TaskCompletionSource();
        new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<App>()
                    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true })
                    .SetupWithoutStarting();
                ready.SetResult();
            }
            catch (Exception e)
            {
                ready.SetException(e);
                return;
            }

            foreach (var action in Work.GetConsumingEnumerable())
            {
                action();
            }
        })
        { IsBackground = true, Name = "Headless UI" }.Start();
        ready.Task.GetAwaiter().GetResult();
    }

    public static void Run(Action test)
    {
        var done = new TaskCompletionSource();
        Work.Add(() =>
        {
            try
            {
                test();
                Dispatcher.UIThread.RunJobs();
                done.SetResult();
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        });
        done.Task.GetAwaiter().GetResult();
    }

    public static void Pump() => Dispatcher.UIThread.RunJobs();
}
