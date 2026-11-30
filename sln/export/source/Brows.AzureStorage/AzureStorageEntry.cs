using System.IO;
using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureStorageEntry : Entry<AzureStorageProvider> {
    internal new AzureStorageProvider Provider => base.Provider;
    internal AzureStorageItem Item { get; private set; }

    internal AzureStorageEntry(AzureStorageProvider provider, AzureStorageItem item) : base(provider) {
        Item = item ?? throw new ArgumentNullException(nameof(item));
    }

    internal async Task<bool> Update(AzureStorageItem item, CancellationToken token) {
        if (Item == item) {
            return false;
        }
        Item = item;
        await Refresh(token);
        return true;
    }

    public bool Leaf => Item.Key is not null;
    public string Extension => Path.GetExtension(Name);
    public AzureStorageStreamGui Stream => new(this);
    public sealed override string ID => Item.ID;
    public sealed override string Name {
        get {
            var isPrefixObject = Leaf && Item.Key == Provider.Location.Path;
            if (isPrefixObject) {
                return Provider.Translation?.Value("AzureStorage_PrefixObject") ?? Item.Name;
            }
            var hasEmptyName = !Leaf && Item.ID == Provider.ID + "/";
            if (hasEmptyName) {
                return (Provider.Translation?.Value("AzureStorage_EmptyName") ?? "(empty)") + "/";
            }
            return Item.Name;
        }
    }
}
