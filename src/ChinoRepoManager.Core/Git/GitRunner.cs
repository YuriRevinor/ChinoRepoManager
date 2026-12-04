using System.Diagnostics;
using System.Text;

namespace ChinoRepoManager.Core.Git;

public sealed record GitResult(int ExitCode, string StdOut, string StdErr, bool TimedOut)
{
    public bool Ok => ExitCode == 0 && !TimedOut;

    public string ErrorText =>
        TimedOut ? "timeout" :
        !string.IsNullOrWhiteSpace(StdErr) ? StdErr.Trim() :
        $"git exited with code {ExitCode}";
}

/// <summary>Runs git.exe without a console window and never lets it prompt for input.</summary>
public sealed class GitRunner
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private readonly string? _extraPath;

    public GitRunner(GitInstall install)
    {
        Install = install;
        _extraPath = install.ExtraPath;
    }

    public GitInstall Install { get; }

    public static TimeSpan DefaultTimeout { get; set; } = TimeSpan.FromSeconds(60);

    public Task<GitResult> RunAsync(string workDir, params string[] args) =>
        RunAsync(workDir, args, null, CancellationToken.None);

    public async Task<GitResult> RunAsync(
        string workDir, IEnumerable<string> args, TimeSpan? timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Install.Executable)
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
        };
        // Same output whatever the user's config says; never touch the index lock.
        foreach (var a in (string[])["--no-pager", "-c", "core.quotepath=false", "-c", "color.ui=false"])
            psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);

        var env = psi.Environment;
        env["GIT_OPTIONAL_LOCKS"] = "0";
        env["GIT_TERMINAL_PROMPT"] = "0";
        env["GCM_INTERACTIVE"] = "never";
        env["GIT_PAGER"] = "cat";
        env["LANG"] = env.TryGetValue("LANG", out var lang) && !string.IsNullOrEmpty(lang) ? lang : "en_US.UTF-8";
        if (_extraPath is not null)
        {
            // Calling mingw64\bin\git.exe directly skips the cmd\git.exe wrapper process;
            // give it the PATH that wrapper would have set (ssh, helpers in usr\bin).
            env["PATH"] = _extraPath + ";" + (env.TryGetValue("PATH", out var p) ? p : "");
            if (!env.ContainsKey("MSYSTEM")) env["MSYSTEM"] = "MINGW64";
            if (!env.ContainsKey("PLINK_PROTOCOL")) env["PLINK_PROTOCOL"] = "ssh";
        }

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return new GitResult(-1, "", ex.Message, false);
        }
        try { process.StandardInput.Close(); } catch { /* process may already be gone */ }

        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? DefaultTimeout);
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* already exited */ }
            if (ct.IsCancellationRequested) throw;
            timedOut = true;
        }

        var outText = await stdout.ConfigureAwait(false);
        var errText = await stderr.ConfigureAwait(false);
        return new GitResult(timedOut ? -1 : process.ExitCode, outText, errText, timedOut);
    }
}
