using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace PsaScan.App.Docs;

/// <summary>
/// Offline model downloads: a port of ServiceBook for Windows' packs.js, using the same folder
/// and layout (packs/&lt;repo&gt;/&lt;path inside data/&gt; plus a .complete marker), so a model
/// downloaded in either program works in both.
/// </summary>
public sealed class ServiceBookPacks
{
    private const string Owner = "citroen-documentation-modern-backup";

    private sealed class Job
    {
        public readonly CancellationTokenSource Cancel = new();
        public long Bytes;
        public long Total;
        public string Phase = "downloading";
    }

    private readonly HttpClient _http;
    private readonly object _lock = new();
    private readonly Dictionary<string, Job> _jobs = new();
    private readonly Dictionary<string, string> _errors = new();

    public ServiceBookPacks(HttpClient http, ServiceBookFiles files)
    {
        _http = http;
        Files = files;
    }

    /// <summary>Raised (on any thread) with the new <see cref="State"/> whenever a download starts, moves on, ends or is deleted.</summary>
    public event Action<JsonObject>? Changed;

    public ServiceBookFiles Files { get; }

    private string Root => Files.PacksDir;
    private string Dir(string repo) => Path.Combine(Root, repo);
    private static bool ValidRepo(string repo) => System.Text.RegularExpressions.Regex.IsMatch(repo, "^[a-z0-9-]+$");

    /// <summary>English only, to save space; pictures, documents and the function tree are all kept.</summary>
    private static bool Wanted(string p)
    {
        if (p.StartsWith("dict/", StringComparison.Ordinal)) return p == "dict/en_GB.json";
        if (p.StartsWith("search/", StringComparison.Ordinal)) return p.StartsWith("search/en_GB/", StringComparison.Ordinal);
        return true;
    }

    public JsonObject State()
    {
        var installed = new JsonObject();
        if (Directory.Exists(Root))
        {
            foreach (var dir in Directory.GetDirectories(Root))
            {
                var marker = Path.Combine(dir, ".complete");
                if (!File.Exists(marker)) continue;
                long.TryParse(SafeRead(marker), out var size);
                installed[Path.GetFileName(dir)] = size;
            }
        }
        var jobs = new JsonObject();
        var errors = new JsonObject();
        lock (_lock)
        {
            foreach (var (repo, j) in _jobs)
                jobs[repo] = new JsonObject { ["bytes"] = j.Bytes, ["total"] = j.Total, ["phase"] = j.Phase };
            foreach (var (repo, e) in _errors) errors[repo] = e;
        }
        return new JsonObject { ["installed"] = installed, ["jobs"] = jobs, ["errors"] = errors };
    }

    private static string SafeRead(string file)
    {
        try { return File.ReadAllText(file).Trim(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    private void Emit() => Changed?.Invoke(State());

    public void Cancel(string repo)
    {
        lock (_lock)
            if (_jobs.TryGetValue(repo, out var j)) j.Cancel.Cancel();
    }

    public void Delete(string repo)
    {
        if (!ValidRepo(repo)) return;
        Cancel(repo);
        try { if (Directory.Exists(Dir(repo))) Directory.Delete(Dir(repo), true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* in use; try again later */ }
        lock (_lock) _errors.Remove(repo);
        Emit();
    }

    /// <summary>Starts a download (does nothing if one is already running for this model).</summary>
    public void Download(string repo, long estimate)
    {
        if (!ValidRepo(repo)) return;
        Job job;
        lock (_lock)
        {
            if (_jobs.ContainsKey(repo)) return;
            job = new Job { Total = estimate };
            _jobs[repo] = job;
            _errors.Remove(repo);
        }
        Emit();
        _ = Task.Run(async () =>
        {
            try
            {
                await RunAsync(repo, job);
            }
            catch (Exception ex)
            {
                if (!job.Cancel.IsCancellationRequested)
                    lock (_lock) _errors[repo] = ex.Message;
            }
            finally
            {
                lock (_lock) _jobs.Remove(repo);
                Emit();
            }
        });
    }

    private async Task RunAsync(string repo, Job job)
    {
        Directory.CreateDirectory(Root);
        var zipFile = Path.Combine(Root, $"{repo}.psascan.zip");
        var tmp = Path.Combine(Root, $"{repo}.psascan.partial");
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        var ct = job.Cancel.Token;
        try
        {
            // 1. download the zip to disk (GitHub doesn't say how big it is, so the estimate is from the manifest)
            var url = $"https://codeload.github.com/{Owner}/{repo}/zip/refs/heads/main";
            using (var res = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                if (!res.IsSuccessStatusCode) throw new IOException($"Download failed (HTTP {(int)res.StatusCode}).");
                if (res.Content.Headers.ContentLength is long len and > 0) job.Total = len;
                await using var input = await res.Content.ReadAsStreamAsync(ct);
                await using var output = File.Create(zipFile);
                var buffer = new byte[1 << 16];
                long last = 0;
                int n;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                    job.Bytes += n;
                    if (job.Bytes - last > 1_000_000) { last = job.Bytes; Emit(); }
                }
            }

            // 2. unpack what ServiceBook uses
            job.Phase = "unpacking";
            Emit();
            long written = 0;
            var dest = Path.GetFullPath(tmp);
            using (var zip = ZipFile.OpenRead(zipFile))
            {
                foreach (var e in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    // Entries look like "ds-1ch5-main/data/docs/X.json"; keep only data/ and what ServiceBook uses.
                    var slash = e.FullName.IndexOf('/');
                    if (slash < 0 || e.FullName.EndsWith('/')) continue;
                    var rel = e.FullName[(slash + 1)..];
                    if (!rel.StartsWith("data/", StringComparison.Ordinal)) continue;
                    var p = rel["data/".Length..];
                    if (!Wanted(p)) continue;
                    var target = Path.GetFullPath(Path.Combine(dest, p.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(dest + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    e.ExtractToFile(target, overwrite: true);
                    written += e.Length;
                }
            }
            if (written == 0) throw new IOException("The download was empty.");

            // 3. swap it in
            if (Directory.Exists(Dir(repo))) Directory.Delete(Dir(repo), true);
            Directory.Move(tmp, Dir(repo));
            File.WriteAllText(Path.Combine(Dir(repo), ".complete"), written.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        finally
        {
            try { if (File.Exists(zipFile)) File.Delete(zipFile); } catch (IOException) { }
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (IOException) { }
        }
    }
}
