using Avalonia;

namespace Bd2Vacuum.Gui;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var code = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return SmokeTest.Failed ? 1 : code;
    }
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseWin32().UseSkia().UseHarfBuzz().LogToTrace();
}
