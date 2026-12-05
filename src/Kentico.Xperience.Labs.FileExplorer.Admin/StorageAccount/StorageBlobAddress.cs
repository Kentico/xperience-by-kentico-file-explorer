using System.Text.RegularExpressions;

namespace Kentico.Xperience.Labs.FileExplorer.StorageAccount;

/// <summary>
/// Input rules for storage account commands and how the path lists (hidden, sensitive, delete-disabled) see a blob. Pure.
/// </summary>
public static partial class StorageBlobAddress
{
    /// <summary>
    /// Root id used for storage account blobs in audit events and content results (<c>Path</c> = blob name, <c>Container</c> set).
    /// </summary>
    public const string ROOT_ID = "storage-account";

    public const int MAX_BLOB_NAME_LENGTH = 1024;

    public const int MAX_CONTINUATION_LENGTH = 4096;

    /// <summary>
    /// Azure container name rules: 3–63 chars, lower-case letters, digits and single hyphens, starting and ending with a letter or digit;
    /// or one of the system containers <c>$root</c>, <c>$logs</c>, <c>$web</c>.
    /// </summary>
    public static bool IsValidContainer(string? container) =>
        container is not null
        && (container is "$root" or "$logs" or "$web" || (container.Length is >= 3 and <= 63 && ContainerName().IsMatch(container)));

    /// <summary>
    /// Blob names the single-blob commands accept: 1–1024 chars, no control characters, no <c>\</c>, and <c>/</c>-separated segments that
    /// are not empty, <c>.</c> or <c>..</c>. The SDK builds a URI from the name, and a URI collapses dot segments and trims slashes, so such a
    /// name would address a different blob (even in another container) than the one the checks ran on. Blobs that really have such names
    /// are listed by scans but can't be opened here.
    /// </summary>
    public static bool IsValidBlobName(string? name) =>
        !string.IsNullOrEmpty(name)
        && name.Length <= MAX_BLOB_NAME_LENGTH
        && !name.Any(char.IsControl)
        && !name.Contains('\\')
        && name.Split('/').All(s => s.Length > 0 && s is not ("." or ".."));

    /// <summary>
    /// Scan prefix: empty, or up to 1024 chars without control characters.
    /// </summary>
    public static bool IsValidPrefix(string? prefix) =>
        prefix is null || (prefix.Length <= MAX_BLOB_NAME_LENGTH && !prefix.Any(char.IsControl));

    /// <summary>
    /// Paths the lists are matched against, in order: the blob name as a content-root-relative path (that is the path CMS.IO maps
    /// to the blob, so entries such as <c>App_Data/...</c> or <c>appsettings*.json</c> mean the same as in the tree), then the
    /// container followed by the blob name. <c>\</c> counts as a separator and empty segments are dropped, so a name can't dodge a rule.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> ListScopes(string container, string blobName)
    {
        string[] segments = blobName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return [segments, [container, .. segments]];
    }

    /// <summary>
    /// Last segment of a blob name (download file name, viewer title).
    /// </summary>
    public static string FileName(string blobName)
    {
        string trimmed = blobName.Replace('\\', '/').TrimEnd('/');
        int slash = trimmed.LastIndexOf('/');
        string name = slash < 0 ? trimmed : trimmed[(slash + 1)..];
        return name.Length == 0 ? "blob" : name;
    }

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9]|-(?=[a-z0-9]))*$", RegexOptions.CultureInvariant)]
    private static partial Regex ContainerName();
}
