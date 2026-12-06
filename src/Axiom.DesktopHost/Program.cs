using System.Text;
using Axiom.Ide.Services.Threading;

namespace Axiom.DesktopHost;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == ForegroundPermission.Command) return ForegroundPermission.Run(args);
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);
        string? framePipe = args.Length == 2 && args[0] == "--frame-pipe" ? args[1] : null;
        if (args.Length != 0 && framePipe is null) { Console.Error.WriteLine("Ожидалось --frame-pipe <имя>."); return 2; }
        using var dispatcher = new Win32HostDispatcher();
        using var host = new DesktopHost(dispatcher, dispatcher,
            () => dispatcher.Post(dispatcher.RequestShutdown), framePipe);
        dispatcher.UnhandledException += error =>
        {
            Console.Error.WriteLine(error);
            host.Shutdown();
        };
        dispatcher.Post(host.Start);
        dispatcher.Run();
        return 0;
    }
}
