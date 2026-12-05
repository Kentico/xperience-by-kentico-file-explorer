using Azure.Storage;
using Azure.Storage.Blobs;

using Kentico.Xperience.AzureStorage;

using Microsoft.Extensions.Logging;

namespace Kentico.Xperience.Labs.FileExplorer.StorageAccount;

/// <summary>
/// The Azure storage account client, or null when this environment has none. Never throws.
/// </summary>
public interface IStorageAccountClientFactory
{
    /// <summary>
    /// True when an account name and shared key are configured. No network call.
    /// </summary>
    public bool IsConfigured { get; }

    public string? AccountName { get; }

    public BlobServiceClient? GetClient();
}

/// <summary>
/// Builds the client from <see cref="AccountInfo.CurrentAccount"/> (the Xperience <c>CMSAzureAccountName</c>, <c>CMSAzureSharedKey</c>,
/// <c>CMSAzureBlobEndPoint</c> settings), with a shared key, like Kentico.Xperience.AzureStorage's default provider. Token credentials
/// (<c>AddAzureStorageCredential</c>) are not used: such hosts show the view as not configured.
/// </summary>
public sealed class AzureStorageAccountClientFactory(ILogger<AzureStorageAccountClientFactory> logger) : IStorageAccountClientFactory
{
    private readonly ILogger<AzureStorageAccountClientFactory> logger = logger;
    private readonly Lock gate = new();
    private BlobServiceClient? client;
    private bool created;

    public bool IsConfigured => ReadAccount() is { } account
        && !string.IsNullOrWhiteSpace(account.AccountName) && !string.IsNullOrWhiteSpace(account.SharedKey);

    public string? AccountName => IsConfigured ? ReadAccount()?.AccountName : null;

    public BlobServiceClient? GetClient()
    {
        lock (gate)
        {
            if (!created)
            {
                client = Create();
                created = true;
            }

            return client;
        }
    }

    private BlobServiceClient? Create()
    {
        if (!IsConfigured || ReadAccount() is not { } account)
        {
            return null;
        }

        try
        {
            return new BlobServiceClient(new Uri(account.BlobEndpoint), new StorageSharedKeyCredential(account.AccountName, account.SharedKey));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Never the exception text in the UI: it can hold the endpoint or key format details.
            logger.LogWarning(ex, "File Explorer could not create the storage account client");
            return null;
        }
    }

    private static AccountInfo? ReadAccount()
    {
        try
        {
            return AccountInfo.CurrentAccount;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }
}
