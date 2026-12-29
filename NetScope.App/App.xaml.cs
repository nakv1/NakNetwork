using System.Windows;
using NetScope.Core.Updates;

namespace NetScope.App;

public partial class App : Application
{
    public static StartupOptions StartupOptions { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        StartupOptions = StartupOptions.Parse(e.Args);
        AppUpdateService.CleanupOldBinary();
        base.OnStartup(e);
    }
}

public sealed class StartupOptions
{
    public string? DevUrl { get; init; }
    public string? Section { get; init; }
    public bool WasJustUpdated { get; init; }

    public static StartupOptions Parse(string[] args)
    {
        string? devUrl = null;
        string? section = null;
        bool wasJustUpdated = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg.StartsWith("--dev-url=", StringComparison.OrdinalIgnoreCase))
                devUrl = arg["--dev-url=".Length..];
            else if (string.Equals(arg, "--dev-url", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                devUrl = args[++i];
            else if (arg.StartsWith("--section=", StringComparison.OrdinalIgnoreCase))
                section = arg["--section=".Length..];
            else if (string.Equals(arg, AppUpdateService.UpdatedArg, StringComparison.OrdinalIgnoreCase))
                wasJustUpdated = true;
        }

        return new StartupOptions
        {
            DevUrl = devUrl,
            Section = section,
            WasJustUpdated = wasJustUpdated
        };
    }
}
