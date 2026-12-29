using NetScope.Core.Diagnostics;
using NetScope.Core.Models;

namespace NetScope.Core.Network;

/// <summary>
/// Безопасная починка сетевого стека Windows стандартными системными командами
/// (сброс DNS-кэша, обновление DHCP IP, очистка ARP-кэша, сброс Winsock).
/// </summary>
public sealed class NetworkRepairService
{
    private readonly ICommandExecutor _executor;
    private readonly Func<bool> _isAdmin;

    public NetworkRepairService(ICommandExecutor? executor = null, Func<bool>? isAdminProvider = null)
    {
        _executor = executor ?? new WindowsCommandExecutor();
        _isAdmin = isAdminProvider ?? WindowsSystemProbe.IsAdministrator;
    }

    public async Task<NetworkRepairResult> ExecuteAsync(string action, CancellationToken ct = default)
    {
        switch (action.ToLowerInvariant())
        {
            case "flush-dns":
            {
                var cmd = await _executor.RunPowerShellAsync("(ipconfig /flushdns 2>&1) -join \"`n\"; exit $LASTEXITCODE", ct: ct).ConfigureAwait(false);
                return new NetworkRepairResult
                {
                    Success = cmd.ExitCode == 0,
                    Action = action,
                    Message = cmd.ExitCode == 0
                        ? "Кэш DNS Windows успешно очищен."
                        : "Не удалось очистить кэш DNS.",
                    Output = cmd.StandardOutput
                };
            }

            case "renew-ip":
            {
                var cmd = await _executor.RunPowerShellAsync(
                    "$o1 = (ipconfig /release 2>&1) -join \"`n\"; $o2 = (ipconfig /renew 2>&1) -join \"`n\"; Write-Output \"$o1`n$o2\"; exit $LASTEXITCODE",
                    timeoutMs: 25000,
                    ct: ct).ConfigureAwait(false);
                return new NetworkRepairResult
                {
                    Success = cmd.ExitCode == 0,
                    Action = action,
                    Message = cmd.ExitCode == 0
                        ? "IP-адрес обновлён у роутера (DHCP release/renew)."
                        : "Не удалось обновить IP-адрес.",
                    Output = cmd.StandardOutput
                };
            }

            case "flush-arp":
            {
                if (!_isAdmin())
                {
                    return new NetworkRepairResult
                    {
                        Success = false,
                        RequiresAdmin = true,
                        Action = action,
                        Message = "Для очистки ARP-кэша нужны права администратора."
                    };
                }

                var cmd = await _executor.RunPowerShellAsync(
                    "(netsh interface ip delete arpcache 2>&1) -join \"`n\"; exit $LASTEXITCODE",
                    ct: ct).ConfigureAwait(false);
                return new NetworkRepairResult
                {
                    Success = cmd.ExitCode == 0,
                    Action = action,
                    Message = cmd.ExitCode == 0
                        ? "Кэш ARP очищен - таблица локальных устройств обновится автоматически."
                        : "Не удалось очистить кэш ARP.",
                    Output = cmd.StandardOutput
                };
            }

            case "reset-winsock":
            {
                if (!_isAdmin())
                {
                    return new NetworkRepairResult
                    {
                        Success = false,
                        RequiresAdmin = true,
                        Action = action,
                        Message = "Для сброса каталога Winsock нужны права администратора."
                    };
                }

                var cmd = await _executor.RunPowerShellAsync(
                    "(netsh winsock reset 2>&1) -join \"`n\"; exit $LASTEXITCODE",
                    ct: ct).ConfigureAwait(false);
                return new NetworkRepairResult
                {
                    Success = cmd.ExitCode == 0,
                    RebootRecommended = cmd.ExitCode == 0,
                    Action = action,
                    Message = cmd.ExitCode == 0
                        ? "Каталог Winsock сброшен. Перезагрузи ПК для полного применения."
                        : "Не удалось сбросить Winsock.",
                    Output = cmd.StandardOutput
                };
            }

            default:
                return new NetworkRepairResult
                {
                    Success = false,
                    Action = action,
                    Message = $"Неизвестное действие починки сети: {action}"
                };
        }
    }
}
