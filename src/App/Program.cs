using System;
using Avalonia;

namespace HaetaePm.App
{
    static class Program
    {
        /// <summary>--vcc and --data point the app at other folders (tests and trials); by default VCC's folder is read and %LOCALAPPDATA%\HaetaePm is ours.</summary>
        public static readonly AppPaths Paths = new AppPaths();

        [STAThread]
        public static void Main(string[] args)
        {
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--vcc") Paths.VccFolder = args[++i];
                else if (args[i] == "--data") Paths.DataFolder = args[++i];
            }
            Language.Load(Paths);
            AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
        }
    }
}
