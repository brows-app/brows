using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureBlobReader {
    private readonly ConditionalWeakTable<AzureStorageCredential, BlobServiceClient> BlobClients = [];

    internal BlobClientOptions BlobOptions { get; } = new();

    internal async Task<AzureStoragePage> List(AzureStorageLocation location,
                                               AzureStorageCredential credential,
                                               string marker,
                                               int size,
                                               CancellationToken token) {
        var result = new List<AzureStorageItem>();
        var endpoint = new Uri("https://" + location.Host);
        var service = BlobClients.GetValue(credential, key => key.SharedKey is null
            ? new BlobServiceClient(endpoint, key.Sas, BlobOptions)
            : new BlobServiceClient(endpoint, key.SharedKey, BlobOptions));
        if (location.Resource is null) {
            var pages = service
                .GetBlobContainersAsync(
                    states: BlobContainerStates.System,
                    cancellationToken: token)
                .AsPages(marker, size);
            await foreach (var page in pages) {
                foreach (var item in page.Values) {
                    result.Add(AzureStorageItem.Folder(location, item.Name, AzureStorageKind.Container));
                }
                return new(result, string.IsNullOrEmpty(page.ContinuationToken) ? null : page.ContinuationToken);
            }
        }
        else {
            var container = service.GetBlobContainerClient(location.Resource);
            var options = new GetBlobsByHierarchyOptions {
                Delimiter = "/",
                Prefix = location.Path,
                Traits = BlobTraits.Metadata
            };
            await foreach (var page in container.GetBlobsByHierarchyAsync(options, token).AsPages(marker, size)) {
                foreach (var item in page.Values) {
                    if (item.IsPrefix) {
                        result.Add(AzureStorageItem.Folder(
                            location: location,
                            name: item.Prefix[location.Path.Length..^1],
                            kind: AzureStorageKind.Prefix));
                        continue;
                    }
                    var blob = item.Blob;
                    var name = blob.Name[location.Path.Length..];
                    var isDirectory =
                        blob.Metadata.TryGetValue("hdi_isfolder", out var flag) &&
                        bool.TryParse(flag, out var folder) &&
                        folder;
                    if (isDirectory) {
                        if (name.Length > 0) {
                            result.Add(AzureStorageItem.Folder(location, name.TrimEnd('/'), AzureStorageKind.Prefix));
                        }
                        continue;
                    }
                    result.Add(new(
                        ID: location.LeafId(blob.Name),
                        Name: name.Length == 0 ? "(prefix object)" : name,
                        Kind: AzureStorageKind.Blob,
                        Key: blob.Name,
                        Length: blob.Properties.ContentLength,
                        Modified: blob.Properties.LastModified,
                        Archived: blob.Properties.AccessTier == AccessTier.Archive,
                        ETag: blob.Properties.ETag?.ToString()));
                }
                return new(result, string.IsNullOrEmpty(page.ContinuationToken) ? null : page.ContinuationToken);
            }
        }
        return new(result, null);
    }

    internal async Task<AzureStorageRead> Read(AzureStorageLocation location,
                                               AzureStorageCredential credential,
                                               AzureStorageItem item,
                                               long? limit,
                                               CancellationToken token) {
        var url = $"https://{location.Host}/{location.Resource}/{AzureStorageLocation.EscapePath(item.Key)}";
        var uri = new Uri(url, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });
        var client = credential.SharedKey is null
            ? new BlobClient(uri, credential.Sas, BlobOptions)
            : new BlobClient(uri, credential.SharedKey, BlobOptions);
        var options = new BlobDownloadOptions();
        if (limit > 0) {
            options.Range = new HttpRange(0, limit);
        }
        var response = await client.DownloadStreamingAsync(options, token);
        return new(response.Value.Content, response.GetRawResponse(), response.Value.Details.ContentLength);
    }
}
