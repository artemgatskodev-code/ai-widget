using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using AiWidget.Core.Updates;
using AiWidget.Platform;

namespace AiWidget.Services;

/// <summary>
/// Self-update from the repo's GitHub releases. Shortly after start and then every few hours it asks for the latest
/// release; a newer one is downloaded, checked against GitHub's SHA-256 and unpacked into the data folder, and
/// <see cref="UpdateReady"/> fires. It is installed when the user agrees (<see cref="Apply"/>), or else at the next
/// start (<see cref="TryApplyPendingAtStartup"/>), by the new package's own installer, which then restarts the widget.
/// Dev builds and side-by-side dev instances (AIW_INSTANCE) never update.
/// </summary>
public sealed class Updater(Settings settings)
{
    private const string DefaultRepo = "artemgatskodev-code/ai-widget";
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1);
    /// <summary>One request to the GitHub API each time (the unauthenticated limit is 60 an hour per IP).</summary>
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(30);
    /// <summary>Starts of the same version that may fail before it is given up on.</summary>
    private const int MaxAttempts = 2;

    private static readonly string Dir = Path.Combine(AppPaths.DataDir, "update");
    private static readonly string PendingFile = Path.Combine(Dir, "pending.json");
    private static readonly string FailedFile = Path.Combine(Dir, "failed.txt");

    /// <summary>AIW_UPDATE_REPO=owner/name points the widget at another repo's releases (for testing).</summary>
    private static string Repo =>
        Environment.GetEnvironmentVariable("AIW_UPDATE_REPO") is { Length: > 0 } repo ? repo : DefaultRepo;

    public static ReleaseVersion? Current { get; } = ReleaseVersion.Of(typeof(Updater).Assembly);

    private static bool Supported =>
        Current is { IsDevBuild: false } && SingleInstance.Suffix == "" && ReleaseVersion.AssetNameForThisMachine() is not null;

    /// <summary>The downloaded version waiting for a restart (raised on a worker thread).</summary>
    public event Action<ReleaseVersion>? UpdateReady;

    public ReleaseVersion? Ready { get; private set; }

    private sealed record Pending(string Version, string Installer, int Attempts);

    public void Start(CancellationToken ct)
    {
        if (!Supported) return;
        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(FirstCheck, ct);
                while (!ct.IsCancellationRequested)
                {
                    if (settings.AutoUpdate && Ready is null)
                    {
                        try { await CheckAsync(ct); }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch (Exception ex) { Log.Error("update check", ex); }
                    }
                    await Task.Delay(CheckEvery, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        }, ct);
    }

    private async Task CheckAsync(CancellationToken ct)
    {
        var assetName = ReleaseVersion.AssetNameForThisMachine()!;
        using var http = CreateClient();

        ReleaseInfo? release;
        using (var response = await http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct))
        {
            if (!response.IsSuccessStatusCode)
            {
                Log.Write($"update check: HTTP {(int)response.StatusCode}");
                return;
            }
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
            release = ReleaseInfo.Parse(doc.RootElement, assetName);
        }
        if (release is null || !(release.Version > Current!)) return;
        if (ReadText(FailedFile) == release.Version.ToString()) return;

        Log.Write($"update: downloading {release.Version}");
        var installer = await DownloadAsync(http, release, ct);
        WritePending(new Pending(release.Version.ToString(), installer, 0));
        Log.Write($"update: {release.Version} ready");
        Ready = release.Version;
        UpdateReady?.Invoke(release.Version);
    }

    /// <summary>Downloads, verifies and unpacks the package; returns the path of its installer script.</summary>
    private static async Task<string> DownloadAsync(HttpClient http, ReleaseInfo release, CancellationToken ct)
    {
        // Only one version is ever kept.
        ClearDownloads();
        Directory.CreateDirectory(Dir);
        var zip = Path.Combine(Dir, $"{release.Version}.zip");
        var target = Path.Combine(Dir, release.Version.ToString());

        using (var response = await http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            await using var file = File.Create(zip);
            await response.Content.CopyToAsync(file, ct);
        }

        await using (var file = File.OpenRead(zip))
        {
            if (release.Size > 0 && file.Length != release.Size)
                throw new InvalidDataException($"size {file.Length}, expected {release.Size}");
            if (release.Sha256 is { } expected)
            {
                var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
                if (actual != expected) throw new InvalidDataException($"SHA-256 {actual}, expected {expected}");
            }
        }

        if (OperatingSystem.IsMacOS())
        {
            // ditto keeps the executable bits and the bundle's symlinks, which ZipFile does not.
            Directory.CreateDirectory(target);
            await RunAsync("/usr/bin/ditto", ["-x", "-k", zip, target], ct);
        }
        else
        {
            ZipFile.ExtractToDirectory(zip, target);
        }
        File.Delete(zip);

        var installer = Path.Combine(target, "AiWidget", OperatingSystem.IsWindows() ? "install.ps1" : "install.sh");
        if (!File.Exists(installer)) throw new InvalidDataException("installer missing from the package");
        return installer;
    }

    /// <summary>Starts the new version's installer and lets it replace and restart the widget. The caller exits.</summary>
    public static bool Launch(string installer)
    {
        try
        {
            ProcessStartInfo psi;
            if (OperatingSystem.IsWindows())
            {
                psi = new ProcessStartInfo("powershell.exe")
                {
                    ArgumentList = { "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", installer, "-Update" },
                    CreateNoWindow = true,
                };
            }
            else
            {
                psi = new ProcessStartInfo("/usr/bin/nohup") { ArgumentList = { "/bin/bash", installer, "--update" } };
            }
            psi.UseShellExecute = false;
            psi.WorkingDirectory = Path.GetDirectoryName(installer)!;
            Process.Start(psi)?.Dispose();
            Log.Write($"update: started {installer}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("update launch", ex);
            return false;
        }
    }

    /// <summary>Installs the downloaded update now. True when the installer runs and the widget should exit.</summary>
    public bool Apply()
    {
        try
        {
            if (ReadPending() is not { } pending) return false;
            WritePending(pending with { Attempts = pending.Attempts + 1 });
            return Launch(pending.Installer);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Error("update apply", ex);
            return false;
        }
    }

    /// <summary>
    /// At start, before the UI: installs an update downloaded by the previous run (true: exit now and let the installer
    /// restart the widget). Also cleans up after an update that went through.
    /// </summary>
    public static bool TryApplyPendingAtStartup()
    {
        try
        {
            if (!Supported || !Directory.Exists(Dir)) return false;
            var pending = ReadPending();
            var version = ReleaseVersion.Parse(pending?.Version);
            if (pending is null || version is null || !(version > Current!) || !File.Exists(pending.Installer))
            {
                // Installed (or nothing usable left): drop the download.
                ClearDownloads();
                return false;
            }
            if (pending.Attempts >= MaxAttempts)
            {
                Log.Write($"update: {pending.Version} did not install, giving up on it");
                File.WriteAllText(FailedFile, pending.Version);
                File.Delete(PendingFile);
                return false;
            }
            if (!Settings.Load().AutoUpdate) return false;

            WritePending(pending with { Attempts = pending.Attempts + 1 });
            return Launch(pending.Installer);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Error("update at start", ex);
            return false;
        }
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AiWidget", Current?.ToString() ?? "0"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    private static async Task RunAsync(string exe, string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"{exe} did not start");
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidOperationException($"{exe} exited with {p.ExitCode}");
    }

    /// <summary>Everything in the update folder except the record of a version that failed to install.</summary>
    private static void ClearDownloads()
    {
        if (!Directory.Exists(Dir)) return;
        foreach (var entry in Directory.EnumerateFileSystemEntries(Dir).Where(e => e != FailedFile))
        {
            if (Directory.Exists(entry)) Directory.Delete(entry, recursive: true);
            else File.Delete(entry);
        }
    }

    private static Pending? ReadPending() =>
        ReadText(PendingFile) is { } json ? JsonSerializer.Deserialize<Pending>(json) : null;

    private static void WritePending(Pending pending)
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(PendingFile, JsonSerializer.Serialize(pending));
    }

    private static string? ReadText(string path) => File.Exists(path) ? File.ReadAllText(path).Trim() : null;
}
