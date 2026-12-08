using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Bd2Vacuum.Gui;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var outputDirectory = desktop.Args is ["--self-test", var path] ? path : null;
            var window = outputDirectory == null ? new MainWindow() : new MainWindow(SmokeTest.CreateModel(outputDirectory));
            desktop.MainWindow = window;
            if (desktop.Args is ["--self-test", var output])
            {
                window.ShowActivated = false;
                window.Opened += async (_, _) => await SmokeTest.RunAsync(window, output);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
