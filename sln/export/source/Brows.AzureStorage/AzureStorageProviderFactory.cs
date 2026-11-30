using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureStorageProviderFactory : ProviderFactory<AzureStorageProvider> {
    [ImportOptional]
    internal ITranslationExport Translation { get; set; }

    [ImportRequired]
    internal AzureStorageSession Session { get; set; }

    internal IAzureStorageReader Reader { get; }

    internal AzureStorageProviderFactory(IAzureStorageReader reader) {
        Reader = reader ?? throw new ArgumentNullException(nameof(reader));
    }

    protected override Task<AzureStorageProvider> CreateFor(string id,
                                                            IPanel panel,
                                                            CancellationToken token) {
        var parsed = AzureStorageLocation.TryParse(id, out var location);
        var provider = parsed ? new AzureStorageProvider(this, location) : null;
        return Task.FromResult(provider);
    }

    public AzureStorageProviderFactory() : this(new AzureStorageReader()) {
    }
}
