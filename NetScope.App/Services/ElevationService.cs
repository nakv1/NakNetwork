using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using NetScope.Core.Diagnostics;

namespace NetScope.App.Services;

public sealed record ElevationRestartResult(bool Started, bool CanceledByUser, string Message);

public static class ElevationService
{
    public static bool IsAdministrator() => WindowsSystemProbe.IsAdministrator();

    public static ElevationRestartResult RestartAsAdministrator(string? section = null, string? pendingFixId = null)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return new ElevationRestartResult(
                false,
                false,
                "Не удалось определить путь к исполняемому файлу NetScope.App.");
        }

        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(section))
            args.Add($"--section={EscapeArg(section)}");
        if (!string.IsNullOrWhiteSpace(pendingFixId))
            args.Add($"--pending-fix={EscapeArg(pendingFixId)}");
        if (!string.IsNullOrWhiteSpace(App.StartupOptions.DevUrl))
            args.Add($"--dev-url={EscapeArg(App.StartupOptions.DevUrl)}");

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = string.Join(' ', args),
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory
        };

        try
        {
            var proc = Process.Start(psi);
            if (proc == null)
            {
                return new ElevationRestartResult(false, false, "Не удалось запустить повышенный процесс NetScope.");
            }
            return new ElevationRestartResult(true, false, "Запущена версия с правами администратора.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED
        {
            return new ElevationRestartResult(
                false,
                true,
                "Запуск от имени администратора отменён в окне UAC.");
        }
        catch (Exception ex)
        {
            return new ElevationRestartResult(
                false,
                false,
                $"Ошибка запуска с правами администратора: {ex.Message}");
        }
    }

    public static (bool Opened, string Message) OpenSystemTool(string target)
    {
        string? fileName = target.ToLowerInvariant() switch
        {
            "location" => "ms-settings:privacy-location",
            "ncpa" => "ncpa.cpl",
            "network-settings" => "ms-settings:network-wifi",
            _ => null
        };

        if (fileName == null)
            return (false, $"Неизвестный системный инструмент: {target}");

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = true
            });
            return (true, "Открыто.");
        }
        catch (Exception ex)
        {
            return (false, $"Не удалось открыть {fileName}: {ex.Message}");
        }
    }

    public static (bool Opened, string Message) OpenRouterAdmin(string ipAddress)
    {
        if (!System.Net.IPAddress.TryParse(ipAddress, out var ip)
            || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return (false, "Некорректный IPv4-адрес роутера.");
        }

        byte[] b = ip.GetAddressBytes();
        bool isPrivate = b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168);

        if (!isPrivate)
            return (false, "Открытие доступно только для локального адреса роутера.");

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = $"http://{ip}/",
                UseShellExecute = true
            });
            return (true, $"Открыта страница роутера http://{ip}/");
        }
        catch (Exception ex)
        {
            return (false, $"Не удалось открыть браузер: {ex.Message}");
        }
    }

    private static string EscapeArg(string value)
    {
        string clean = value.Replace("\"", "").Replace("\r", "").Replace("\n", "");
        return clean.Contains(' ') ? $"\"{clean}\"" : clean;
    }
}
