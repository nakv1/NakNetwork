using System.Diagnostics;
using System.Text;

namespace NetScope.Core.Diagnostics;

public sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut = false);

public interface ICommandExecutor
{
    Task<CommandResult> RunPowerShellAsync(string script, int timeoutMs = 15000, CancellationToken ct = default);
    Task<CommandResult> RunExecutableAsync(string fileName, string arguments, int timeoutMs = 15000, CancellationToken ct = default);
}

public sealed class WindowsCommandExecutor : ICommandExecutor
{
    public Task<CommandResult> RunPowerShellAsync(string script, int timeoutMs = 15000, CancellationToken ct = default)
    {
        string wrapped =
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8\n" +
            "$OutputEncoding = [System.Text.Encoding]::UTF8\n" +
            "$ErrorActionPreference = 'SilentlyContinue'\n" +
            script;

        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(wrapped));
        return RunExecutableAsync(
            "powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            timeoutMs,
            ct);
    }

    public async Task<CommandResult> RunExecutableAsync(
        string fileName,
        string arguments,
        int timeoutMs = 15000,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return new CommandResult(-1, string.Empty, $"Не удалось запустить {fileName}: {ex.Message}");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            timedOut = true;
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Игнорируем гонку при завершении процесса
            }
        }

        string stdout = string.Empty;
        string stderr = string.Empty;
        try
        {
            stdout = await stdoutTask.ConfigureAwait(false);
            stderr = await stderrTask.ConfigureAwait(false);
        }
        catch
        {
            // При таймауте или отмене чтение потоков может прерваться
        }

        int exitCode = timedOut ? -1 : (process.HasExited ? process.ExitCode : -1);
        return new CommandResult(exitCode, stdout.Trim(), stderr.Trim(), timedOut);
    }
}
