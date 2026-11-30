using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using System;
using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureStorageReader : IAzureStorageReader {
    private readonly AzureBlobReader Blobs = new();
    private readonly AzureFileReader Files = new();

    private Task<AzureStorageRead> Download(AzureStorageLocation location,
                                            AzureStorageCredential credential,
                                            AzureStorageItem item,
                                            long? limit,
                                            CancellationToken token) {
        return location.Blob
            ? Blobs.Read(location, credential, item, limit, token)
            : Files.Read(location, credential, item, limit, token);
    }

    internal AzureStorageReader(HttpPipelineTransport transport = null) {
        foreach (var options in new ClientOptions[] { Blobs.BlobOptions, Files.FileOptions }) {
            options.Retry.MaxRetries = 3;
            options.Retry.MaxDelay = TimeSpan.FromSeconds(10);
            options.Diagnostics.IsLoggingEnabled = false;
            options.Diagnostics.IsDistributedTracingEnabled = false;
            options.Diagnostics.IsTelemetryEnabled = false;
            if (transport is not null) {
                options.Transport = transport;
            }
        }
    }

    public async Task<AzureStoragePage> List(AzureStorageLocation location,
                                             AzureStorageCredential credential,
                                             string marker,
                                             int size,
                                             CancellationToken token) {
        try {
            return location.Blob
                ? await Blobs.List(location, credential, marker, size, token)
                : await Files.List(location, credential, marker, size, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) {
            throw new OperationCanceledException(token);
        }
        catch (Exception ex) {
            throw AzureStorageException.From(ex, "List");
        }
    }

    public async Task<AzureStorageRead> Read(AzureStorageLocation location,
                                             AzureStorageCredential credential,
                                             AzureStorageItem item,
                                             long? limit,
                                             CancellationToken token) {
        try {
            try {
                return await Download(location, credential, item, limit, token);
            }
            catch (RequestFailedException ex) when (ex.Status == 416 && limit > 0) {
                /*
                 * A range starting at byte zero is unsatisfiable on an empty object.
                 */
                return await Download(location, credential, item, null, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) {
            throw new OperationCanceledException(token);
        }
        catch (Exception ex) {
            throw AzureStorageException.From(ex, "Read");
        }
    }
}
