using System.Diagnostics;
using NetScope.Core.Diagnostics;

namespace NetScope.App.Services;

public static class ElevationService
{
    public static bool IsAdministrator() => WindowsSystemProbe.IsAdministrator();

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

    public static (bool Opened, string Message) OpenExternalUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !uri.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Разрешено открытие только ссылок https://github.com.");
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.ToString(),
                UseShellExecute = true
            });
            return (true, "Открыто.");
        }
        catch (Exception ex)
        {
            return (false, $"Не удалось открыть ссылку: {ex.Message}");
        }
    }
}
