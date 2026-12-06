using System.Runtime.CompilerServices;
using System.Text;

using Kentico.Xperience.Labs.FileExplorer.ExternalStorage;

namespace Kentico.Xperience.Labs.FileExplorer.Tests;

/// <summary>
/// In-memory external storage: containers of items, flat ordinal listing, continuation token = last name of the page, version counter.
/// </summary>
internal sealed class FakeStorageProvider(string id, string permissionName = "BrowseFake") : IExternalStorageProvider
{
    private sealed class Item(byte[] content, DateTime modifiedUtc)
    {
        public byte[] Content { get; set; } = content;
        public DateTime ModifiedUtc { get; set; } = modifiedUtc;
        public int Version { get; set; } = 1;
    }

    private readonly SortedDictionary<string, SortedDictionary<string, Item>> containers = new(StringComparer.Ordinal);

    public string Id { get; } = id;
    public string DisplayName { get; set; } = $"Fake {id}";
    public string PermissionName { get; } = permissionName;
    public bool IsConfigured { get; set; } = true;
    public string? AccountName => IsConfigured ? $"{Id}-account" : null;

    /// <summary>
    /// Thrown by every storage call when set.
    /// </summary>
    public Exception? Failure { get; set; }

    /// <summary>
    /// Runs before a delete (e.g. to change the item in between).
    /// </summary>
    public Action? BeforeDelete { get; set; }

    public int ListItemsCalls { get; private set; }

    public List<string> Deleted { get; } = [];

    public FakeStorageProvider Container(string name)
    {
        _ = containers.TryAdd(name, new(StringComparer.Ordinal));
        return this;
    }

    public FakeStorageProvider Add(string container, string name, string content = "x")
    {
        Container(container);
        containers[container][name] = new(Encoding.UTF8.GetBytes(content), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        return this;
    }

    public void Change(string container, string name)
    {
        var item = containers[container][name];
        item.Content = [.. item.Content, (byte)'!'];
        item.Version++;
    }

    public bool Exists(string container, string name) => containers.TryGetValue(container, out var c) && c.ContainsKey(name);

    public async IAsyncEnumerable<ExternalStorageContainer> ListContainers([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ThrowIfFailing();
        foreach (string name in containers.Keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return new(name, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        }
    }

    public Task<ExternalStorageItemPage> ListItems(string container, string prefix, string? continuationToken, int pageSizeHint,
        CancellationToken cancellationToken)
    {
        ListItemsCalls++;
        ThrowIfFailing();
        var items = Get(container)
            .Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal)
                && (continuationToken is null || string.CompareOrdinal(kv.Key, continuationToken) > 0))
            .Take(pageSizeHint + 1)
            .ToList();
        var page = items.Take(pageSizeHint).Select(kv => new ExternalStorageItem(kv.Key, kv.Value.Content.Length, kv.Value.ModifiedUtc)).ToList();
        return Task.FromResult(new ExternalStorageItemPage(page, items.Count > pageSizeHint ? page[^1].Name : null));
    }

    public Task<ExternalStorageItemProperties> GetProperties(string container, string name, CancellationToken cancellationToken)
    {
        ThrowIfFailing();
        var item = GetItem(container, name);
        return Task.FromResult(new ExternalStorageItemProperties(item.Content.Length, "text/plain", null, item.ModifiedUtc,
            item.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), [new("Kind", "fake")]));
    }

    public Task<Stream> OpenRead(string container, string name, string? version, CancellationToken cancellationToken)
    {
        ThrowIfFailing();
        var item = GetItem(container, name);
        CheckVersion(item, version);
        return Task.FromResult<Stream>(new MemoryStream(item.Content, false));
    }

    public Task Delete(string container, string name, string? version, CancellationToken cancellationToken)
    {
        ThrowIfFailing();
        BeforeDelete?.Invoke();
        var item = GetItem(container, name);
        CheckVersion(item, version);
        _ = containers[container].Remove(name);
        Deleted.Add($"{container}/{name}");
        return Task.CompletedTask;
    }

    public bool IsValidContainer(string container) => container == container.ToLowerInvariant();

    public bool IsValidItemName(string name) => !name.Split('/').Contains("..");

    private SortedDictionary<string, Item> Get(string container) =>
        containers.TryGetValue(container, out var c) ? c : throw new ExternalStorageException(ExternalStorageErrorCode.NotFound);

    private Item GetItem(string container, string name) =>
        Get(container).TryGetValue(name, out var item) ? item : throw new ExternalStorageException(ExternalStorageErrorCode.NotFound);

    private static void CheckVersion(Item item, string? version)
    {
        if (version is not null && version != item.Version.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            throw new ExternalStorageException(ExternalStorageErrorCode.Changed);
        }
    }

    private void ThrowIfFailing()
    {
        if (Failure is { } failure)
        {
            throw failure;
        }
    }
}

internal sealed class FakeMappingProvider(string providerId, IReadOnlyList<StorageItemMapping> mappings, IReadOnlyList<string>? unresolved = null)
    : IExternalStorageMappingProvider
{
    public string ProviderId { get; } = providerId;

    public Task<StorageMappings> GetMappings(CancellationToken cancellationToken) =>
        Task.FromResult(new StorageMappings(mappings, unresolved ?? []));
}
