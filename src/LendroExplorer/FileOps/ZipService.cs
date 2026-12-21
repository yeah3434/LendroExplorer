using System.IO;
using System.IO.Compression;
using LendroExplorer.Core.Paths;
using LendroExplorer.Services;

namespace LendroExplorer.FileOps;

public sealed record ZipEntryInfo(string Name, string FullPath, bool IsDirectory, long Size, DateTimeOffset Modified);

public sealed class ZipService
{
    private static readonly byte[] EmptyArchive = [0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
    private readonly FileOperationService _operations;

    public ZipService(FileOperationService operations)
    {
        _operations = operations;
    }

    public static bool IsZipPath(string path)
    {
        return path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(path);
    }

    public static (string Archive, string Inner)? SplitArchivePath(string path)
    {
        var normalized = PathText.Normalize(path);
        var segments = PathText.GetSegments(normalized);
        foreach (var segment in segments)
        {
            if (!IsZipPath(segment))
            {
                continue;
            }

            var inner = normalized.Length > segment.Length ? normalized[(segment.Length + 1)..] : string.Empty;
            return (segment, inner.Replace('\\', '/'));
        }

        return null;
    }

    public IReadOnlyList<ZipEntryInfo> List(string archive, string inner, CancellationToken cancellationToken)
    {
        var prefix = inner.Length == 0 ? string.Empty : inner.TrimEnd('/') + "/";
        var results = new Dictionary<string, ZipEntryInfo>(StringComparer.OrdinalIgnoreCase);

        using var stream = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = entry.FullName.Replace('\\', '/');
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || name.Length == prefix.Length)
            {
                continue;
            }

            var remainder = name[prefix.Length..];
            var slash = remainder.IndexOf('/');
            if (slash >= 0)
            {
                var folder = remainder[..slash];
                results.TryAdd(folder, new ZipEntryInfo(folder, prefix + folder, true, 0, entry.LastWriteTime));
                continue;
            }

            results[remainder] = new ZipEntryInfo(remainder, name, false, entry.Length, entry.LastWriteTime);
        }

        return results.Values.ToList();
    }

    public async Task<string?> ExtractEntryForOpenAsync(string archive, string entryPath, CancellationToken cancellationToken)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(archive.ToLowerInvariant())))[..16];
        var target = Path.Combine(AppPaths.TempDirectory, "zip", hash, entryPath.Replace('/', '\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        await using var stream = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = zip.GetEntry(entryPath) ?? zip.Entries.FirstOrDefault(candidate => string.Equals(candidate.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            return null;
        }

        await using var source = entry.Open();
        await using var destination = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.Read);
        await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        return target;
    }

    public async Task<string?> ExtractAllAsync(string archive, nint owner)
    {
        var parent = PathText.GetParent(archive);
        if (parent is null)
        {
            return null;
        }

        var name = Path.GetFileNameWithoutExtension(archive);
        var created = await _operations.CreateAsync(parent, name, true, null, owner).ConfigureAwait(true);
        var folder = created.CreatedPaths.FirstOrDefault();
        if (folder is null)
        {
            return null;
        }

        await _operations.CopyEnumerationAsync(archive, folder, owner).ConfigureAwait(true);
        return folder;
    }

    public async Task<string?> CompressAsync(IReadOnlyList<string> paths, nint owner)
    {
        if (paths.Count == 0 || PathText.GetParent(paths[0]) is not { } parent)
        {
            return null;
        }

        var template = Path.Combine(AppPaths.TempDirectory, "empty.zip");
        Directory.CreateDirectory(AppPaths.TempDirectory);
        if (!File.Exists(template))
        {
            await File.WriteAllBytesAsync(template, EmptyArchive).ConfigureAwait(true);
        }

        var baseName = paths.Count == 1 ? Path.GetFileNameWithoutExtension(paths[0].TrimEnd('\\')) : PathText.GetName(parent);
        var created = await _operations.CreateAsync(parent, baseName + ".zip", false, template, owner).ConfigureAwait(true);
        var archive = created.CreatedPaths.FirstOrDefault();
        if (archive is null)
        {
            return null;
        }

        await _operations.CopyAsync(paths, archive, owner).ConfigureAwait(true);
        return archive;
    }
}
