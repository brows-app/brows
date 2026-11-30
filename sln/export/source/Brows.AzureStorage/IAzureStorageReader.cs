using System.Threading.Tasks;

namespace Brows;

internal interface IAzureStorageReader {
    Task<AzureStoragePage> List(AzureStorageLocation location,
                                AzureStorageCredential credential,
                                string marker,
                                int size,
                                CancellationToken token);

    Task<AzureStorageRead> Read(AzureStorageLocation location,
                                AzureStorageCredential credential,
                                AzureStorageItem item,
                                long? limit,
                                CancellationToken token);
}
