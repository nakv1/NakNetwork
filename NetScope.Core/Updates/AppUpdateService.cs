using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace NetScope.Core.Updates;

public sealed class UpdateCheckResult
{
    public bool Checked { get; set; }
    public bool Available { get; set; }
    public string CurrentVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string ReleaseUrl { get; set; } = string.Empty;
    public string ExeDownloadUrl { get; set; } = string.Empty;
    public string ShaDownloadUrl { get; set; } = string.Empty;
    public bool CanSelfUpdate { get; set; }
    public List<string> ReleaseNotes { get; set; } = new();
    public string? ErrorMessage { get; set; }
}

public sealed class ReleaseNotesResult
{
    public string Version { get; set; } = string.Empty;
    public List<string> Items { get; set; } = new();
    public string Url { get; set; } = string.Empty;
}

public sealed class UpdateProgressEvent
{
    public int Percent { get; set; }
    public string Stage { get; set; } = string.Empty;
}

/// <summary>
/// Автоматическая проверка и установка обновлений NakNetwork через GitHub Releases
/// с обязательной проверкой контрольной суммы SHA-256 и перезапуском без повторного UAC.
/// </summary>
public static class AppUpdateService
{
    public const string RepoSlug = "nakv1/NakNetwork";
    public const string ExeAssetName = "NakNetwork.exe";
    public const string ShaAssetName = "NakNetwork.exe.sha256";
    public const string UpdatedArg = "--updated";

    private static readonly string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoSlug}/releases/latest";

    private static readonly HttpClient ApiHttp = CreateClient(TimeSpan.FromSeconds(10), "application/vnd.github+json");
    private static readonly HttpClient DownloadHttp = CreateClient(Timeout.InfiniteTimeSpan, "application/octet-stream");

    private static HttpClient CreateClient(TimeSpan timeout, string accept)
    {
        var client = new HttpClient { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NakNetwork-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd(accept);
        return client;
    }

    public static string ExePath => Environment.ProcessPath ?? string.Empty;

    /// <summary>
    /// Самообновление доступно для портативного одного exe (в обычной dev-сборке рядом лежит NakNetwork.dll).
    /// </summary>
    public static bool CanSelfUpdate =>
        ExePath.Length > 0
        && ExePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && !File.Exists(Path.Combine(AppContext.BaseDirectory, "NakNetwork.dll"));

    public static async Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken ct = default)
    {
        var result = new UpdateCheckResult
        {
            CurrentVersion = NormalizeVersionString(currentVersion),
            CanSelfUpdate = CanSelfUpdate
        };

        try
        {
            using var resp = await ApiHttp.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                result.ErrorMessage = $"GitHub ответил кодом {(int)resp.StatusCode}.";
                return result;
            }

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseLatestReleaseJson(json, currentVersion, CanSelfUpdate);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            result.ErrorMessage = $"Не удалось проверить обновления: {ex.Message}";
            return result;
        }
    }

    public static UpdateCheckResult ParseLatestReleaseJson(string json, string currentVersion, bool canSelfUpdate)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        string url = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";
        string body = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";

        string exeUrl = string.Empty;
        string shaUrl = string.Empty;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                string link = asset.TryGetProperty("browser_download_url", out var l) ? l.GetString() ?? "" : "";
                if (name.Equals(ExeAssetName, StringComparison.OrdinalIgnoreCase)) exeUrl = link;
                else if (name.Equals(ShaAssetName, StringComparison.OrdinalIgnoreCase)) shaUrl = link;
            }
        }

        Version? latest = ParseVersion(tag);
        Version current = ParseVersion(currentVersion)
            ?? Assembly.GetEntryAssembly()?.GetName().Version
            ?? new Version(1, 0, 0);

        bool available = latest != null && Normalize(latest) > Normalize(current);

        return new UpdateCheckResult
        {
            Checked = true,
            Available = available,
            CurrentVersion = Normalize(current).ToString(3),
            LatestVersion = latest != null ? Normalize(latest).ToString(3) : tag.TrimStart('v', 'V'),
            ReleaseUrl = url,
            ExeDownloadUrl = exeUrl,
            ShaDownloadUrl = shaUrl,
            CanSelfUpdate = canSelfUpdate,
            ReleaseNotes = ExtractBulletNotes(body)
        };
    }

    public static async Task<ReleaseNotesResult?> GetNotesAsync(string version, CancellationToken ct = default)
    {
        string cleanVer = NormalizeVersionString(version);
        string[] urls =
        [
            $"https://api.github.com/repos/{RepoSlug}/releases/tags/v{cleanVer}",
            LatestReleaseApiUrl
        ];

        foreach (string apiUrl in urls)
        {
            try
            {
                using var resp = await ApiHttp.GetAsync(apiUrl, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    continue;

                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? cleanVer : cleanVer;
                string body = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
                string url = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";

                var items = ExtractBulletNotes(body);
                if (items.Count > 0)
                {
                    return new ReleaseNotesResult
                    {
                        Version = tag.TrimStart('v', 'V'),
                        Items = items,
                        Url = url
                    };
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Пробуем запасной URL
            }
        }

        return null;
    }

    /// <summary>
    /// Скачивает новый NakNetwork.exe рядом с текущим, сверяет SHA-256 и безопасно подменяет файл.
    /// </summary>
    public static async Task InstallAsync(
        UpdateCheckResult info,
        IProgress<UpdateProgressEvent>? progress = null,
        CancellationToken ct = default)
    {
        if (!CanSelfUpdate)
            throw new InvalidOperationException("Автообновление доступно только для портативной сборки NakNetwork.exe.");

        if (string.IsNullOrWhiteSpace(info.ExeDownloadUrl) || string.IsNullOrWhiteSpace(info.ShaDownloadUrl))
            throw new InvalidOperationException("В релизе на GitHub не найдены файлы NakNetwork.exe или NakNetwork.exe.sha256.");

        string exe = ExePath;
        string newPath = exe + ".new";
        string oldPath = exe + ".old";

        progress?.Report(new UpdateProgressEvent { Percent = 2, Stage = "Загрузка контрольной суммы SHA-256..." });
        string rawSha = await DownloadHttp.GetStringAsync(info.ShaDownloadUrl, ct).ConfigureAwait(false);
        string expectedHash = rawSha.Trim().Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        if (expectedHash.Length != 64)
            throw new InvalidDataException("Некорректный файл контрольной суммы SHA-256.");

        try
        {
            progress?.Report(new UpdateProgressEvent { Percent = 5, Stage = $"Скачивание NakNetwork v{info.LatestVersion}..." });
            using (var resp = await DownloadHttp.GetAsync(info.ExeDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? -1;
                await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = File.Create(newPath);

                byte[] buf = new byte[81920];
                long done = 0;
                int lastPct = 5;
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    done += n;
                    if (total > 0)
                    {
                        int pct = Math.Clamp((int)(5 + done * 87 / total), 5, 92);
                        if (pct != lastPct)
                        {
                            lastPct = pct;
                            progress?.Report(new UpdateProgressEvent
                            {
                                Percent = pct,
                                Stage = $"Скачивание NakNetwork v{info.LatestVersion}..."
                            });
                        }
                    }
                }
            }

            progress?.Report(new UpdateProgressEvent { Percent = 95, Stage = "Проверка контрольной суммы SHA-256..." });
            string actualHash;
            await using (var fs = File.OpenRead(newPath))
            {
                byte[] hashBytes = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
                actualHash = Convert.ToHexString(hashBytes);
            }

            if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Контрольная сумма SHA-256 не совпала - обновление отменено.");
        }
        catch
        {
            TryDelete(newPath);
            throw;
        }

        progress?.Report(new UpdateProgressEvent { Percent = 99, Stage = "Установка новой версии и перезапуск..." });
        TryDelete(oldPath);
        File.Move(exe, oldPath);
        try
        {
            File.Move(newPath, exe);
        }
        catch
        {
            File.Move(oldPath, exe);
            throw;
        }

        progress?.Report(new UpdateProgressEvent { Percent = 100, Stage = "Готово! Перезапускаю NakNetwork..." });
    }

    public static void RestartUpdated()
    {
        Process.Start(new ProcessStartInfo(ExePath, UpdatedArg)
        {
            UseShellExecute = false
        });
    }

    public static void CleanupOldBinary()
    {
        string oldPath = ExePath + ".old";
        if (ExePath.Length == 0 || !File.Exists(oldPath))
            return;

        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 20 && File.Exists(oldPath); i++)
            {
                TryDelete(oldPath);
                await Task.Delay(500).ConfigureAwait(false);
            }
        });
    }

    public static List<string> ExtractBulletNotes(string markdownBody)
    {
        if (string.IsNullOrWhiteSpace(markdownBody))
            return new List<string>();

        return markdownBody
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            .Select(line => line[2..].Trim().Replace("**", "", StringComparison.Ordinal).Replace("`", "", StringComparison.Ordinal))
            .Where(line => line.Length > 0)
            .Take(16)
            .ToList();
    }

    public static Version? ParseVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        string digits = new(raw.Where(c => char.IsDigit(c) || c == '.').ToArray());
        return Version.TryParse(digits, out var v) ? v : null;
    }

    public static Version Normalize(Version v)
        => new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));

    private static string NormalizeVersionString(string v)
        => ParseVersion(v) is { } parsed ? Normalize(parsed).ToString(3) : v.TrimStart('v', 'V');

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }
}
