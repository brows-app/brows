using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureStorageTempLifecycle : IExportAndInit, IExportAndKill {
    Task IExportAndInit.Init(IExportContext context, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        AzureStorageTemp.Clean();
        return Task.CompletedTask;
    }

    void IExportAndKill.Kill() {
        AzureStorageTemp.Shutdown();
    }
}
