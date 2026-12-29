using System.Windows;

namespace NetScope.App;

public partial class App : Application
{
    public static StartupOptions StartupOptions { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        StartupOptions = StartupOptions.Parse(e.Args);
        base.OnStartup(e);
    }
}

public sealed class StartupOptions
{
    public string? DevUrl { get; init; }
    public string? Section { get; init; }
    public string? PendingFixId { get; init; }

    public static StartupOptions Parse(string[] args)
    {
        string? devUrl = null;
        string? section = null;
        string? pendingFixId = null;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg.StartsWith("--dev-url=", StringComparison.OrdinalIgnoreCase))
                devUrl = arg["--dev-url=".Length..];
            else if (string.Equals(arg, "--dev-url", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                devUrl = args[++i];
            else if (arg.StartsWith("--section=", StringComparison.OrdinalIgnoreCase))
                section = arg["--section=".Length..];
            else if (arg.StartsWith("--pending-fix=", StringComparison.OrdinalIgnoreCase))
                pendingFixId = arg["--pending-fix=".Length..];
        }

        return new StartupOptions
        {
            DevUrl = devUrl,
            Section = section,
            PendingFixId = pendingFixId
        };
    }
}
