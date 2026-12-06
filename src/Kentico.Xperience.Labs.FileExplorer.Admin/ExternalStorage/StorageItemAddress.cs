namespace Kentico.Xperience.Labs.FileExplorer.ExternalStorage;

/// <summary>
/// Provider-neutral input limits for storage commands and how the path lists (hidden, sensitive, delete-disabled) see an item. Pure.
/// Provider naming syntax is checked by <see cref="IExternalStorageProvider.IsValidContainer"/> and
/// <see cref="IExternalStorageProvider.IsValidItemName"/>.
/// </summary>
public static class StorageItemAddress
{
    /// <summary>
    /// Prefix of the root id used for external storage items in audit events and content results (<c>Path</c> = item name,
    /// <c>Container</c> set), followed by the provider id, e.g. <c>storage-azure</c>.
    /// </summary>
    public const string ROOT_ID_PREFIX = "storage-";

    public const int MAX_CONTAINER_NAME_LENGTH = 255;

    public const int MAX_ITEM_NAME_LENGTH = 1024;

    public const int MAX_CONTINUATION_LENGTH = 4096;

    /// <summary>
    /// Root id of a provider's items, e.g. <c>storage-azure</c>.
    /// </summary>
    public static string RootId(string providerId) => ROOT_ID_PREFIX + providerId;

    /// <summary>
    /// Container: 1–255 chars, no control characters, no <c>/</c> or <c>\</c>.
    /// </summary>
    public static bool IsWithinContainerLimits(string? container) =>
        !string.IsNullOrEmpty(container)
        && container.Length <= MAX_CONTAINER_NAME_LENGTH
        && !container.Any(char.IsControl)
        && container.IndexOfAny(['/', '\\']) < 0;

    /// <summary>
    /// Item name: 1–1024 chars, no control characters.
    /// </summary>
    public static bool IsWithinItemNameLimits(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= MAX_ITEM_NAME_LENGTH && !name.Any(char.IsControl);

    /// <summary>
    /// Scan prefix: empty, or up to 1024 chars without control characters.
    /// </summary>
    public static bool IsValidPrefix(string? prefix) =>
        prefix is null || (prefix.Length <= MAX_ITEM_NAME_LENGTH && !prefix.Any(char.IsControl));

    /// <summary>
    /// Continuation token: empty, or up to 4096 chars.
    /// </summary>
    public static bool IsValidContinuation(string? token) => token is null || token.Length <= MAX_CONTINUATION_LENGTH;

    /// <summary>
    /// Paths the lists are matched against, in order: the item name as a content-root-relative path (that is the path CMS.IO maps
    /// to the item, so entries such as <c>App_Data/...</c> or <c>appsettings*.json</c> mean the same as in the tree), then the
    /// container followed by the item name. <c>\</c> counts as a separator and empty segments are dropped, so a name can't dodge a rule.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> ListScopes(string container, string itemName)
    {
        string[] segments = itemName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return [segments, [container, .. segments]];
    }

    /// <summary>
    /// Last segment of an item name (download file name, viewer title).
    /// </summary>
    public static string FileName(string itemName)
    {
        string trimmed = itemName.Replace('\\', '/').TrimEnd('/');
        int slash = trimmed.LastIndexOf('/');
        string name = slash < 0 ? trimmed : trimmed[(slash + 1)..];
        return name.Length == 0 ? "item" : name;
    }
}
