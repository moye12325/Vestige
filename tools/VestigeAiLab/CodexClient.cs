using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace VestigeAiLab;

// Only metadata goes into the review. Never use a service file as executable configuration.
internal sealed record ProfileStamp(long Bytes, long LastWriteTicks)
{
    public static ProfileStamp Read(FileStream file) => new(file.Length, File.GetLastWriteTimeUtc(file.SafeFileHandle).Ticks);
}

internal sealed record CodexProfile(int Index, string FilePath, string BaseUrl, string Executable,
    string ExeDigest, string Model, string? Variable, ProfileStamp? Stamp = null)
{
    private static FileInfo[] Candidates(string? folder)
    {
        var root = new DirectoryInfo(Inputs.Local(folder ?? throw new LabError("config-dir")));
        var files = root.EnumerateFiles("*.txt").Where(f => f.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)
            && !f.Attributes.HasFlag(FileAttributes.ReparsePoint)).Take(101).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        if (files.Length is 0 or > 100) throw new LabError("profile-count");
        return files;
    }

    public static string List(string? folder) => Wire.Json(new
    {
        profiles = Candidates(folder).Select((f,i) => new { index = i+1, bytes = f.Length })
    });

    public static CodexProfile Select(Func<string,string?> take)
    {
        var files = Candidates(take("config-dir"));
        if (!int.TryParse(take("profile"), out int index) || index < 1 || index > files.Length)
            throw new LabError("profile");
        var file = files[index-1];
        bool twoLine = take("two-line") != null;
        string? variable = take("key-env");
        if (twoLine == (variable != null)) throw new LabError("config");
        using var input = OpenProfile(file.FullName);
        string url = Address(input, twoLine);
        string path = take("codex-exe") ?? throw new LabError("codex-exe");
        if (!Path.IsPathFullyQualified(path)) throw new LabError("codex-exe");
        var exe = new FileInfo(Inputs.Local(path, true));
        if (!exe.Exists || exe.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            !exe.Name.Equals("codex.exe",StringComparison.OrdinalIgnoreCase)) throw new LabError("codex-exe");
        string model = take("model") ?? "gpt-6.1-sol";
        Service.CheckNames(model, variable ?? "LAB_CODEX_RUNTIME");
        if (model.StartsWith('-')) throw new LabError("config");
        using var binary = exe.OpenRead();
        string digest = Convert.ToHexString(SHA256.HashData(binary));
        return new(index, file.FullName, url, exe.FullName, digest, model, variable, twoLine ? ProfileStamp.Read(input) : null);
    }

    private static FileStream OpenProfile(string path)
    {
        Inputs.Local(path, true);
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new LabError("profile");
        // No read-ahead: preflight must stop before the second line.
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
    }

    private static string Address(Stream stream, bool twoLine)
    {
        Span<byte> line = stackalloc byte[512];
        int n = 0;
        int b;
        while ((b = stream.ReadByte()) is not (-1 or 10 or 13))
        {
            if (n == line.Length) throw new LabError("profile-format");
            line[n++] = (byte)b;
        }
        if (twoLine && b == 13 && stream.ReadByte() != 10) throw new LabError("profile-format");
        string text = Encoding.UTF8.GetString(line[..n]).TrimStart('\uFEFF').Trim();
        var field = Regex.Match(text, "^base_url\\s*=\\s*\"([^\"]+)\"$");
        if (field.Success) text = field.Groups[1].Value;
        if (!Regex.IsMatch(text, @"\Ahttps://[a-zA-Z0-9.-]+(?::[0-9]{1,5})?(?:/v1(?:/responses)?)?/?\z") ||
            !Uri.TryCreate(text,UriKind.Absolute,out var uri) || uri.HostNameType != UriHostNameType.Dns ||
            !uri.Host.Contains('.') || uri.Host.EndsWith('.') || uri.IsLoopback || uri.Port == 0)
            throw new LabError("profile-format");
        return uri.GetLeftPart(UriPartial.Authority) + "/v1";
    }

    // Called only after explicit send and review verification. Recheck the destination
    // on the same read-locked handle as the second line. Never store it in the record.
    public string? RuntimeKey(Func<string,string?> readKey)
    {
        if (Variable != null) return readKey(Variable);
        using var input = OpenProfile(FilePath);
        if (Stamp != ProfileStamp.Read(input) || Address(input, true) != BaseUrl)
            throw new LabError("review-required");
        long remaining = input.Length - input.Position;
        if (remaining is < 1 or > 4098) throw new LabError("key-unavailable");
        Span<byte> data = stackalloc byte[(int)remaining];
        try
        {
            input.ReadExactly(data);
            int n = data.Length;
            if (data[n-1] == 10)
            {
                n--;
                if (n > 0 && data[n-1] == 13) n--;
            }
            if (n is < 1 or > 4096 || data[..n].ContainsAnyExceptInRange((byte)33,(byte)126))
                throw new LabError("key-unavailable");
            return Encoding.ASCII.GetString(data[..n]);
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    public string Review(string snapshot, string prompt) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(Wire.Json(new { provider = "codex", profile = this, snapshot, prompt }))));
}

internal sealed class CodexClient(CodexProfile profile, Func<string,string?> readKey,
    Func<ProcessStartInfo,string,CancellationToken,Task<string>>? run = null, Action<string>? trace = null) : IProvider
{
    public static string Prompt(Request request) => "Return only the requested JSON. Do not use tools or access files.\n" + Service.Prompt(request);

    public Task<Response> Decide(Request request, CancellationToken ct) => Ask<Response>(Prompt(request),ct);

    internal async Task<T> Ask<T>(string prompt, CancellationToken ct) where T : class
    {
        ct.ThrowIfCancellationRequested();
        using var binary = File.OpenRead(profile.Executable);
        if (Convert.ToHexString(await SHA256.HashDataAsync(binary, ct)) != profile.ExeDigest)
            throw new LabError("review-required");
        ct.ThrowIfCancellationRequested();
        var key = profile.RuntimeKey(readKey);
        if (string.IsNullOrWhiteSpace(key) || key.Any(c => c < 33 || c > 126)) throw new LabError("key-unavailable");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        Exception? failure = null;
        var root = Directory.CreateTempSubdirectory("vestige-codex-");
        try
        {
            var home = root.CreateSubdirectory("client").FullName;
            var work = root.CreateSubdirectory("work").FullName;
            // All TOML values except the validated HTTPS base are fixed. No arbitrary headers,
            // credentials, startup hooks or provider options from the selected text file.
            await File.WriteAllTextAsync(Path.Combine(home,"config.toml"), $$"""
                model_provider = "lab"
                cli_auth_credentials_store = "file"
                project_doc_max_bytes = 0
                [analytics]
                enabled = false
                [feedback]
                enabled = false
                [model_providers.lab]
                name = "Lab"
                base_url = "{{profile.BaseUrl}}"
                wire_api = "responses"
                requires_openai_auth = false
                env_key = "LAB_CODEX_RUNTIME"
                request_max_retries = 0
                stream_max_retries = 0
                """, timeout.Token);
            var start = new ProcessStartInfo(profile.Executable)
            {
                WorkingDirectory = work, CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
            };
            start.Environment.Clear();
            foreach (var name in new[]{"SystemRoot","WINDIR","COMSPEC","PATHEXT","PROCESSOR_ARCHITECTURE"})
                start.Environment[name] = Environment.GetEnvironmentVariable(name);
            foreach (var name in new[]{"USERPROFILE","HOME","TEMP","TMP","APPDATA","LOCALAPPDATA"})
                start.Environment[name] = root.FullName;
            start.Environment["PATH"] = Environment.SystemDirectory;
            start.Environment["CODEX_HOME"] = home;
            start.Environment["LAB_CODEX_RUNTIME"] = key;
            foreach (var arg in new[]{"exec","--model",profile.Model,"--ephemeral","--sandbox","read-only",
                "--no-subagents","--no-read-memories","--web-search","disabled","--skip-git-repo-check",
                "--disable","shell_tool","--disable","unified_exec","--disable","hooks","--disable","apps",
                "--disable","computer_use","--disable","image_generation","--color","never","-"})
                start.ArgumentList.Add(arg);
            string output = await (run ?? Execute)(start, prompt, timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            return Wire.Read<T>(output);
        }
        catch (Exception e)
        {
            failure = e switch
            {
                OperationCanceledException when ct.IsCancellationRequested => new OperationCanceledException(ct),
                OperationCanceledException => new LabError("timeout"),
                LabError => e,
                _ => new LabError("codex-failed")
            };
            if (ReferenceEquals(e, failure)) throw;
            throw failure;
        }
        finally
        {
            // Do not change attributes of files a child may have linked. Never mask the request error.
            try { root.Delete(true); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                if (failure == null) throw new LabError("cleanup-failed");
                failure.Data["cleanup"] = "failed";
            }
        }
    }

    private async Task<string> Execute(ProcessStartInfo start, string prompt, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job.IsInvalid) throw new LabError("codex-isolation");
        using var child = Process.Start(start) ?? throw new LabError("codex-failed");
        bool stopped = false;
        try
        {
            // Attach before sending the prompt. The private job contains only this invocation.
            if (!AssignProcessToJobObject(job,child.SafeHandle)) throw new LabError("codex-isolation");
            trace?.Invoke("started");
            var stdout = Drain(child.StandardOutput, ct);
            var stderr = Drain(child.StandardError, ct, tail:true);
            await child.StandardInput.WriteAsync(prompt.AsMemory(), ct);
            child.StandardInput.Close();
            trace?.Invoke("input closed");
            await child.WaitForExitAsync(ct);
            trace?.Invoke($"exited pipes={stdout.Status}/{stderr.Status}");
            // Background helpers may retain copies of both write handles after exec exits.
            // Stop just this job; buffered output can now reach EOF without discarding bytes.
            if (!TerminateJobObject(job,1)) throw new LabError("codex-isolation");
            stopped = true;
            return await Collect(stdout, stderr, child.ExitCode, ct);
        }
        finally
        {
            if (!stopped)
                TerminateJobObject(job,1);
            if (!child.HasExited)
            {
                try
                {
                    child.Kill(entireProcessTree:true);
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
                }
                catch (Exception e) when (ct.IsCancellationRequested &&
                    e is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
                {
                    // Preserve the cancellation cause even if the child exited during termination.
                    ct.ThrowIfCancellationRequested();
                }
            }
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);
    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
    [DllImport("kernel32.dll")]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint code);

    internal static async Task<string> Collect(Task<string> stdout, Task<string> stderr, int exitCode, CancellationToken ct)
    {
        // An inherited pipe can outlive its parent even when the underlying read ignores cancellation.
        var streams = await Task.WhenAll(stdout,stderr).WaitAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (exitCode != 0)
        {
            var status = Regex.Match(streams[1], @"unexpected status (401|403|429|5[0-9]{2})\b");
            if (status.Success) throw new LabError("http-"+status.Groups[1].Value);
            // Never infer status from unqualified numbers in echoed image statistics.
            if (Regex.IsMatch(streams[1], @"\b429 Too Many Requests\b")) throw new LabError("http-429");
            throw new LabError("codex-failed");
        }
        if (streams[0].Length > 16384) throw new LabError("response");
        return streams[0];
    }

    private static async Task<string> Drain(StreamReader reader, CancellationToken ct, bool tail=false)
    {
        var result = new StringBuilder();
        var buffer = new char[4096];
        int size;
        while ((size = await reader.ReadAsync(buffer,ct)) > 0)
        {
            // A hundred-row prompt echoed by the CLI can exhaust the prefix before a terminal error.
            // Retain a bounded suffix for diagnostics only; oversized stdout must still be rejected.
            const int limit=16385;
            if (tail && result.Length+size>limit) result.Remove(0,result.Length+size-limit);
            result.Append(buffer,0,Math.Min(size,limit-result.Length));
        }
        return result.ToString();
    }
}
