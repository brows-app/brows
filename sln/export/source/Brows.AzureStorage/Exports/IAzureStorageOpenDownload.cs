using System.Threading.Tasks;

namespace Brows.Exports;

internal interface IAzureStorageOpenDownload : IExport {
    Task<bool> Work(string path, CancellationToken token);
}
