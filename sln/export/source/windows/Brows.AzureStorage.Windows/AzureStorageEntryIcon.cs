using Brows.Exports;
using Brows.Win32;
using System;
using System.IO;
using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureStorageEntryIcon : IAzureStorageEntryIcon {
    [ImportRequired]
    internal IWin32WindowsServices Services { get; set; }

    async Task<bool> IAzureStorageEntryIcon.Work(bool directory,
                                                 string extension,
                                                 Action<object> set,
                                                 CancellationToken token) {
        if (set is null) {
            return false;
        }
        var task = directory
            ? Services.GetIconSource(Win32StockIcon.Folder, token)
            : string.IsNullOrEmpty(extension)
                ? Services.GetIconSource(Win32StockIcon.DocNoAssoc, token)
                : Services.GetIconSource(extension, FileAttributes.None, token);
        set(await task);
        return true;
    }
}
