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
    Func<ProcessStartInfo,string,CancellationToken,Task<string>>? run = null) : IProvider
{
    public static string Prompt(Request request) => "Return only the requested JSON. Do not use tools or access files.\n" + Service.Prompt(request);

    public async Task<Response> Decide(Request request, CancellationToken ct)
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
            string output = await (run ?? Execute)(start, Prompt(request), timeout.Token);
            return Wire.Read<Response>(output);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new LabError("timeout"); }
        catch (OperationCanceledException) { throw; }
        catch (LabError) { throw; }
        catch (Exception) { throw new LabError("codex-failed"); }
        finally { root.Delete(true); }
    }

    private static async Task<string> Execute(ProcessStartInfo start, string prompt, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var child = Process.Start(start) ?? throw new LabError("codex-failed");
        try
        {
            var stdout = Drain(child.StandardOutput, ct);
            var stderr = Drain(child.StandardError, ct);
            await child.StandardInput.WriteAsync(prompt.AsMemory(), ct);
            child.StandardInput.Close();
            await child.WaitForExitAsync(ct);
            var output = await stdout;
            var error = await stderr;
            if (child.ExitCode != 0)
            {
                var status = Regex.Match(error,@"unexpected status (401|403|429|5[0-9]{2})\b");
                throw new LabError(status.Success ? "http-"+status.Groups[1].Value : "codex-failed");
            }
            if (output.Length > 16384) throw new LabError("response");
            return output;
        }
        finally
        {
            if (!child.HasExited) { child.Kill(entireProcessTree:true); await child.WaitForExitAsync(); }
        }
    }

    private static async Task<string> Drain(StreamReader reader, CancellationToken ct)
    {
        var result = new StringBuilder();
        var buffer = new char[4096];
        int size;
        while ((size = await reader.ReadAsync(buffer,ct)) > 0)
            result.Append(buffer,0,Math.Min(size,16385-result.Length));
        return result.ToString();
    }
}
