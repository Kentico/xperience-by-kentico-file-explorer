namespace Kentico.Xperience.Labs.FileExplorer.FileSystem;

/// <summary>
/// Read-only/hidden/system flags. Missing (null) for blob storage.
/// </summary>
public sealed record FileAttributeFlags(bool ReadOnly, bool Hidden, bool System);

/// <summary>
/// One file or folder as read from a source. Dates are UTC; null when the source does not provide them.
/// </summary>
public sealed record FileEntryInfo(
    string Name,
    bool IsDirectory,
    long? Size,
    DateTime? CreatedUtc,
    DateTime? ModifiedUtc,
    FileAttributeFlags? Attributes,
    bool IsLink);

/// <summary>
/// Reads one kind of storage. The only write is <see cref="DeleteFile"/>. Enumeration is lazy and throws when the folder is unreadable.
/// </summary>
public interface IFileSource
{
    public FileSourceKind Kind { get; }

    /// <summary>
    /// Direct children of <paramref name="fullPath"/>. Does not follow links.
    /// </summary>
    public IEnumerable<FileEntryInfo> EnumerateChildren(FileExplorerRoot root, string fullPath);

    /// <summary>
    /// The entry at <paramref name="fullPath"/>, or null when it does not exist.
    /// </summary>
    public FileEntryInfo? GetEntry(FileExplorerRoot root, string fullPath);

    public bool IsReparsePoint(FileExplorerRoot root, string fullPath);

    /// <summary>
    /// Opens the file at <paramref name="fullPath"/> for reading (shared read/write, so files in use can be read). Only after <see cref="PathGuard"/>.
    /// </summary>
    public Stream OpenRead(FileExplorerRoot root, string fullPath);

    /// <summary>
    /// Deletes the single file at <paramref name="fullPath"/> (never a folder, never a link). Only after <see cref="PathGuard"/>
    /// and the delete checks of <see cref="IFileExplorerService.DeleteFile"/>. Throws <see cref="FileNotFoundException"/> when it is not a plain file.
    /// </summary>
    public void DeleteFile(FileExplorerRoot root, string fullPath);
}

/// <summary>
/// Application files (content root, web root) through <see cref="System.IO"/>.
/// </summary>
public sealed class SystemFileSource : IFileSource
{
    private static readonly EnumerationOptions childOptions = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    public FileSourceKind Kind => FileSourceKind.System;

    public IEnumerable<FileEntryInfo> EnumerateChildren(FileExplorerRoot root, string fullPath) =>
        new DirectoryInfo(fullPath).EnumerateFileSystemInfos("*", childOptions).Select(ToEntry);

    public FileEntryInfo? GetEntry(FileExplorerRoot root, string fullPath)
    {
        var dir = new DirectoryInfo(fullPath);
        if (dir.Exists)
        {
            return ToEntry(dir);
        }

        var file = new FileInfo(fullPath);
        return file.Exists ? ToEntry(file) : null;
    }

    public bool IsReparsePoint(FileExplorerRoot root, string fullPath) => IsSystemReparsePoint(fullPath);

    public Stream OpenRead(FileExplorerRoot root, string fullPath) =>
        new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16 * 1024, FileOptions.SequentialScan);

    public void DeleteFile(FileExplorerRoot root, string fullPath)
    {
        // Re-checked right before the delete: a missing file, a folder or a link (swapped in since the checks) is not deleted.
        var info = new FileInfo(fullPath);
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.Directory) || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new FileNotFoundException();
        }

        info.Delete();
    }

    internal static bool IsSystemReparsePoint(string fullPath)
    {
        try
        {
            var info = new FileInfo(fullPath);
            // FileInfo reads attributes of directories too; -1 when missing.
            return (int)info.Attributes != -1 && info.Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Fails closed: attributes that can't be read count as a link, so the path is never followed.
            return true;
        }
    }

    private static FileEntryInfo ToEntry(FileSystemInfo info)
    {
        var attributes = info.Attributes;
        bool isDirectory = attributes.HasFlag(FileAttributes.Directory);

        return new FileEntryInfo(
            info.Name,
            isDirectory,
            isDirectory ? null : ((FileInfo)info).Length,
            info.CreationTimeUtc,
            info.LastWriteTimeUtc,
            new FileAttributeFlags(
                attributes.HasFlag(FileAttributes.ReadOnly),
                attributes.HasFlag(FileAttributes.Hidden),
                attributes.HasFlag(FileAttributes.System)),
            attributes.HasFlag(FileAttributes.ReparsePoint));
    }
}

/// <summary>
/// Mapped storage paths through <c>CMS.IO</c>, so the provider mapped in this environment (local, Azure Blob, S3, custom) is used.
/// </summary>
public sealed class CmsIOFileSource : IFileSource
{
    public FileSourceKind Kind => FileSourceKind.CmsIO;

    public IEnumerable<FileEntryInfo> EnumerateChildren(FileExplorerRoot root, string fullPath)
    {
        var dir = CMS.IO.StorageHelper.GetDirectoryInfo(fullPath);
        if (!dir.Exists)
        {
            throw new DirectoryNotFoundException();
        }

        foreach (var sub in dir.EnumerateDirectories())
        {
            yield return ToEntry(root, sub);
        }

        foreach (var file in dir.EnumerateFiles())
        {
            yield return ToEntry(root, file);
        }
    }

    public FileEntryInfo? GetEntry(FileExplorerRoot root, string fullPath)
    {
        var dir = CMS.IO.StorageHelper.GetDirectoryInfo(fullPath);
        if (dir.Exists)
        {
            return ToEntry(root, dir);
        }

        var file = CMS.IO.StorageHelper.GetFileInfo(fullPath);
        return file.Exists ? ToEntry(root, file) : null;
    }

    /// <summary>
    /// Blob storage (Azure, Amazon) has no links. Local and custom providers (which may be disk-backed) are checked at the
    /// target physical path; a path that doesn't exist on disk there is not a link.
    /// </summary>
    public bool IsReparsePoint(FileExplorerRoot root, string fullPath) =>
        root.Provider is StorageProviderKind.Local or StorageProviderKind.Custom
        && SystemFileSource.IsSystemReparsePoint(CMS.IO.AbstractStorageProvider.GetTargetPhysicalPath(fullPath));

    /// <summary>
    /// Opens through the provider mapped to the path (local or blob).
    /// </summary>
    public Stream OpenRead(FileExplorerRoot root, string fullPath) => CMS.IO.StorageHelper.GetFileInfo(fullPath).OpenRead();

    /// <summary>
    /// Deletes through the provider mapped to the path (local or blob).
    /// </summary>
    public void DeleteFile(FileExplorerRoot root, string fullPath)
    {
        // Re-checked right before the delete: a missing file, a folder or a link is not deleted.
        var file = CMS.IO.StorageHelper.GetFileInfo(fullPath);
        if (!file.Exists || CMS.IO.StorageHelper.GetDirectoryInfo(fullPath).Exists || IsReparsePoint(root, fullPath))
        {
            throw new FileNotFoundException();
        }

        file.Delete();
    }

    private static FileEntryInfo ToEntry(FileExplorerRoot root, CMS.IO.DirectoryInfo dir)
    {
        // CMS.IO.DirectoryInfo has no attributes: locally mapped folders are read at their target physical path.
        FileAttributeFlags? flags = null;
        bool isLink = false;
        if (root.Provider == StorageProviderKind.Local)
        {
            try
            {
                var attributes = new DirectoryInfo(CMS.IO.AbstractStorageProvider.GetTargetPhysicalPath(dir.FullName)).Attributes;
                if ((int)attributes != -1)
                {
                    flags = new FileAttributeFlags(
                        attributes.HasFlag(FileAttributes.ReadOnly),
                        attributes.HasFlag(FileAttributes.Hidden),
                        attributes.HasFlag(FileAttributes.System));
                    isLink = attributes.HasFlag(FileAttributes.ReparsePoint);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Attributes unavailable: shown as "Not available".
            }
        }

        return new FileEntryInfo(
            dir.Name,
            true,
            null,
            root.IsVirtualFolderStorage ? null : ValidDate(dir.CreationTime),
            root.IsVirtualFolderStorage ? null : ValidDate(dir.LastWriteTime),
            flags,
            isLink);
    }

    private static FileEntryInfo ToEntry(FileExplorerRoot root, CMS.IO.FileInfo file)
    {
        FileAttributeFlags? flags = null;
        bool isLink = false;
        if (!root.IsVirtualFolderStorage)
        {
            var attributes = file.Attributes;
            flags = new FileAttributeFlags(
                attributes.HasFlag(CMS.IO.FileAttributes.ReadOnly),
                attributes.HasFlag(CMS.IO.FileAttributes.Hidden),
                attributes.HasFlag(CMS.IO.FileAttributes.System));
            isLink = attributes.HasFlag(CMS.IO.FileAttributes.ReparsePoint);
        }

        return new FileEntryInfo(
            file.Name,
            false,
            file.Length,
            ValidDate(file.CreationTime),
            ValidDate(file.LastWriteTime),
            flags,
            isLink);
    }

    private static DateTime? ValidDate(DateTime value) =>
        value <= DateTime.MinValue.AddDays(1) || value.Year < 1980 ? null : value.ToUniversalTime();
}

/// <summary>
/// Picks the source for a root and answers reparse-point checks for <see cref="PathGuard"/>.
/// </summary>
public sealed class FileSourceResolver(IEnumerable<IFileSource> sources) : IReparsePointProbe
{
    private readonly Dictionary<FileSourceKind, IFileSource> sources = sources.ToDictionary(s => s.Kind);

    public IFileSource For(FileExplorerRoot root) => sources[root.Source];

    public bool IsReparsePoint(FileExplorerRoot root, string fullPath) => For(root).IsReparsePoint(root, fullPath);
}
