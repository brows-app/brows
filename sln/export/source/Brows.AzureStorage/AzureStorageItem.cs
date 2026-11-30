namespace Brows;

internal sealed record AzureStorageItem(string ID,
                                        string Name,
                                        AzureStorageKind Kind,
                                        string Key = null,
                                        long? Length = null,
                                        DateTimeOffset? Modified = null,
                                        bool Archived = false,
                                        string ETag = null) {
    internal static AzureStorageItem Folder(AzureStorageLocation location, string name, AzureStorageKind kind) {
        var label = name.Length == 0 ? "(empty)" : name;
        return new(location.Id + AzureStorageLocation.Escape(name) + "/", label + "/", kind);
    }
}
