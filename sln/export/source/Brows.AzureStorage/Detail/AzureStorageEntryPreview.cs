namespace Brows.Detail;

internal sealed class AzureStorageEntryPreview : ProviderDetail {
    protected override ProviderDetail Clone(Provider provider) {
        return provider is AzureStorageProvider sftpProvider
            ? new AzureStorageEntryPreview(sftpProvider)
            : null;
    }

    public AzureStorageEntryPreview(AzureStorageProvider provider) : base(provider) {
    }
}
