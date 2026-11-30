using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureStorageProvideIO : IProvideIO, IProviderExport<AzureStorageProvider> {
    public Task<bool> Work(ICollection<IProvidedIO> io,
                           ICommandSource source,
                           IProvider target,
                           IOperationProgress progress,
                           CancellationToken token) {
        ArgumentNullException.ThrowIfNull(io);
        if (token.IsCancellationRequested) {
            token.ThrowIfCancellationRequested();
        }
        if (target is not AzureStorageProvider provider) {
            return Task.FromResult(false);
        }
        var entries = source?.Items
            ?.OfType<AzureStorageEntry>()
            ?.Where(entry => entry.Leaf && ReferenceEquals(entry.Provider, provider))
            ?.ToArray();
        var noFilesSelected = entries is null || entries.Length == 0;
        if (noFilesSelected) {
            return Task.FromResult(false);
        }
        io.Add(new ProvidedIO { StreamSets = [new StreamSet(entries)] });
        return Task.FromResult(true);
    }

    private sealed class StreamSet : EntryStreamSet {
        private readonly IReadOnlyList<AzureStorageEntry> Entries;

        internal StreamSet(IReadOnlyList<AzureStorageEntry> entries) {
            Entries = entries ?? throw new ArgumentNullException(nameof(entries));
        }

        protected sealed override IEnumerable<IEntryStreamSource> StreamSource() {
            return Entries.Select(entry => new AzureStoragePreviewStreamSource(entry, readLimit: null));
        }
    }
}
