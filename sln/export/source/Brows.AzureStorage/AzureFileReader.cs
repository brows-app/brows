using Azure;
using Azure.Storage.Files.Shares;
using Azure.Storage.Files.Shares.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureFileReader {
    private readonly ConcurrentDictionary<string, bool> OmitTimestamps = new();
    private readonly ConditionalWeakTable<AzureStorageCredential, ShareServiceClient> ShareClients = new();

    internal ShareClientOptions FileOptions { get; } = new() { AllowTrailingDot = true };

    internal async Task<AzureStoragePage> List(AzureStorageLocation location,
                                               AzureStorageCredential credential,
                                               string marker,
                                               int size,
                                               CancellationToken token) {
        var result = new List<AzureStorageItem>();
        var endpoint = new Uri("https://" + location.Host);
        var service = ShareClients.GetValue(credential, key => key.SharedKey is null
            ? new ShareServiceClient(endpoint, key.Sas, FileOptions)
            : new ShareServiceClient(endpoint, key.SharedKey, FileOptions));
        if (location.Resource is null) {
            await foreach (var page in service.GetSharesAsync(cancellationToken: token).AsPages(marker, size)) {
                foreach (var share in page.Values) {
                    OmitTimestamps[location.BaseId + share.Name] =
                        share.Properties.Protocols == ShareProtocols.Nfs;
                    result.Add(AzureStorageItem.Folder(location, share.Name, AzureStorageKind.Share));
                }
                return new(result, string.IsNullOrEmpty(page.ContinuationToken)
                    ? null
                    : page.ContinuationToken);
            }
        }
        else {
            var share = service.GetShareClient(location.Resource);
            var directory = location.Path.Length == 0
                ? share.GetRootDirectoryClient()
                : share.GetDirectoryClient(location.Path[..^1]);
            var key = location.BaseId + location.Resource;
            var omit = OmitTimestamps.GetValueOrDefault(key);
            while (true) {
                var options = new ShareDirectoryGetFilesAndDirectoriesOptions {
                    Traits = omit ? ShareFileTraits.None : ShareFileTraits.Timestamps
                };
                try {
                    var pages = directory.GetFilesAndDirectoriesAsync(options, token).AsPages(marker, size);
                    await foreach (var page in pages) {
                        foreach (var item in page.Values) {
                            var path = location.Path + item.Name;
                            result.Add(item.IsDirectory
                                ? AzureStorageItem.Folder(location, item.Name, AzureStorageKind.Directory)
                                : new(
                                    ID: location.LeafId(path),
                                    Name: item.Name,
                                    Kind: AzureStorageKind.File,
                                    Key: path,
                                    Length: item.FileSize,
                                    Modified: item.Properties?.LastWrittenOn ?? item.Properties?.LastModified));
                        }
                        return new(Items: result, Marker: string.IsNullOrEmpty(page.ContinuationToken)
                            ? null
                            : page.ContinuationToken);
                    }
                    break;
                }
                catch (RequestFailedException ex) when (!omit && ex.Status == 400) {
                    OmitTimestamps[key] = omit = true;
                }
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
            ? new ShareFileClient(uri, credential.Sas, FileOptions)
            : new ShareFileClient(uri, credential.SharedKey, FileOptions);
        var options = new ShareFileDownloadOptions();
        if (limit > 0) {
            options.Range = new HttpRange(0, limit);
        }
        var response = await client.DownloadAsync(options, token);
        return new(inner: response.Value.Content,
                   response: response.GetRawResponse(),
                   length: response.Value.ContentLength);
    }
}
