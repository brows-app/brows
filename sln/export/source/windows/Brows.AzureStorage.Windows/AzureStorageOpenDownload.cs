using Brows.Exports;
using System;
using System.IO;
using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureStorageOpenDownload : IAzureStorageOpenDownload {
    [ImportRequired]
    internal IOpenFile OpenFile { get; set; }

    async Task<bool> IAzureStorageOpenDownload.Work(string path, CancellationToken token) {
        try {
            await File.WriteAllTextAsync(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n", token);
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        }
        catch (IOException) {
            return false;
        }
        catch (UnauthorizedAccessException) {
            return false;
        }
        return await OpenFile.Work(path, token);
    }
}
