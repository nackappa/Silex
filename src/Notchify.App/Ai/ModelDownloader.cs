using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using ICSharpCode.SharpZipLib.BZip2;
using ICSharpCode.SharpZipLib.Tar;
using Notchify.Core.Diagnostics;

namespace Notchify.App.Ai;

/// <summary>A file to download once: pinned URL, exact size and SHA-256.</summary>
public sealed record ModelFile(string Url, long SizeBytes, string Sha256)
{
    public string FileName => Path.GetFileName(new Uri(Url).AbsolutePath);
}

/// <summary>
/// Downloads model files with resume support and integrity checks, and unpacks
/// .tar.bz2 archives (optionally keeping only some entries). Used for the voice models.
/// </summary>
public static class ModelDownloader
{
    /// <summary>Downloads <paramref name="file"/> into <paramref name="directory"/> unless already there and valid.</summary>
    public static async Task<string> DownloadAsync(ModelFile file, string directory, IProgress<long>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, file.FileName);
        if (File.Exists(target) && new FileInfo(target).Length == file.SizeBytes) return target;

        var part = target + ".part";
        long existing = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (existing > file.SizeBytes) { File.Delete(part); existing = 0; }

        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Notchify/1.0 (Windows desktop app)");
        using var request = new HttpRequestMessage(HttpMethod.Get, file.Url);
        if (existing > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existing, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (existing > 0 && response.StatusCode != System.Net.HttpStatusCode.PartialContent) existing = 0;
        response.EnsureSuccessStatusCode();

        await using (var source = await response.Content.ReadAsStreamAsync(ct))
        await using (var sink = new FileStream(part, existing > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
        {
            var buffer = new byte[1 << 20];
            var received = existing;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await sink.WriteAsync(buffer.AsMemory(0, read), ct);
                received += read;
                progress?.Report(received);
            }
        }

        string hash;
        await using (var check = File.OpenRead(part)) hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(check, ct));
        if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(part);
            throw new IOException($"Integrity check failed for {file.FileName}.");
        }
        File.Move(part, target, overwrite: true);
        return target;
    }

    /// <summary>
    /// Extracts a .tar.bz2 into <paramref name="destination"/>. When <paramref name="keep"/> is
    /// given, only entries whose file name it accepts are written (and folders are flattened
    /// to the archive's top-level directory).
    /// </summary>
    public static void ExtractTarBz2(string archive, string destination, Func<string, bool>? keep = null)
    {
        Directory.CreateDirectory(destination);
        var root = Path.GetFullPath(destination);
        using var file = File.OpenRead(archive);
        using var bz = new BZip2InputStream(file);
        using var tar = new TarInputStream(bz, System.Text.Encoding.UTF8);
        TarEntry? entry;
        while ((entry = tar.GetNextEntry()) is not null)
        {
            if (entry.IsDirectory) continue;
            var name = entry.Name.Replace('\\', '/');
            // Drop the archive's own top-level folder ("vits-piper-xyz/...").
            var slash = name.IndexOf('/');
            var relative = slash >= 0 ? name[(slash + 1)..] : name;
            if (relative.Length == 0 || (keep is not null && !keep(relative))) continue;

            var path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // no path traversal
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var output = File.Create(path);
            tar.CopyEntryContents(output);
        }
        Log.Info($"Extracted {Path.GetFileName(archive)}.");
    }
}
