using System;
using System.Threading.Tasks;

namespace Brows.Exports;

internal interface IAzureStorageEntryIcon : IExport {
    Task<bool> Work(bool directory, string extension, Action<object> set, CancellationToken token);
}
