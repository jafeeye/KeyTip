using System.Threading;

namespace KeyTip;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        var settings = AppSettings.Load();
        using var singleInstance = new Mutex(true, @"Local\KeyTip.SingleInstance", out bool isFirstInstance);
        if (settings.multiProcess == 0 && !isFirstInstance) return;
        AppSettings.ApplyAutostart(settings.autostart);
        var main = new OverlayForm(settings);
        _ = main.Handle; // Create the hidden window handle so global hotkeys register even when show=0.
        Application.Run(main);
    }
}

