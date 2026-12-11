using System.Text;
using Axiom.Bytecode;

namespace Axiom.Standalone;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (Console.IsInputRedirected)
            Console.InputEncoding = new UTF8Encoding(false);
        try
        {
            var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Не определён путь EXE.");
            // Build-time only, on the unsealed self-contained runner.
            if (args is ["--prepare-template", var destination] &&
                Path.GetFileName(executable).Equals(StandaloneProgramFile.TemplateFileName, StringComparison.OrdinalIgnoreCase) &&
                !StandaloneProgramFile.IsSealed(executable))
            {
                StandaloneProgramFile.CreateTemplate(executable, destination);
                return 0;
            }
            if (args.Length != 0)
                throw new ArgumentException("Аргументы автономного EXE пока не поддерживаются.");
            using var package = StandaloneProgramFile.LoadPackage(executable);
            return NativeProgramHost.Run(package, executable);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or NotSupportedException or BadImageFormatException or System.ComponentModel.Win32Exception or DllNotFoundException)
        {
            Console.Error.WriteLine("axiom: ошибка автономной программы: " + error.Message);
            return 2;
        }
    }
}
