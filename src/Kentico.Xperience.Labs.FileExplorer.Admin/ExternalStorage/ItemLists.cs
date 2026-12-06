using Kentico.Xperience.Labs.FileExplorer.FileSystem;

namespace Kentico.Xperience.Labs.FileExplorer.ExternalStorage;

/// <summary>
/// The Files tab's lists applied to an external storage item (see <see cref="StorageItemAddress.ListScopes"/>): a match in any scope counts.
/// </summary>
public sealed class ItemLists(HiddenPathMatcher hidden, SensitivePathMatcher sensitive, DeleteDisabledPathMatcher deleteDisabled)
{
    private readonly HiddenPathMatcher hidden = hidden;
    private readonly SensitivePathMatcher sensitive = sensitive;
    private readonly DeleteDisabledPathMatcher deleteDisabled = deleteDisabled;

    /// <summary>
    /// Fails closed: a match timeout counts as hidden.
    /// </summary>
    public bool IsHidden(string container, string name)
    {
        try
        {
            return StorageItemAddress.ListScopes(container, name).Any(hidden.IsHidden);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return true;
        }
    }

    public string? SensitiveMatch(string container, string name) =>
        StorageItemAddress.ListScopes(container, name).Select(sensitive.FindMatch).FirstOrDefault(m => m is not null);

    public string? DeleteDisabledMatch(string container, string name) =>
        StorageItemAddress.ListScopes(container, name).Select(deleteDisabled.FindMatch).FirstOrDefault(m => m is not null);
}
