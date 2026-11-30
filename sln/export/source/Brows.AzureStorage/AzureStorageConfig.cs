using System.Collections.Generic;

namespace Brows;

internal sealed class AzureStorageConfig : EntryConfig {
    protected override IEnumerable<string> DefaultKeyInit() {
        return ["Name", "Kind", "Length", "Modified"];
    }

    protected override IEnumerable<KeyValuePair<string, EntrySortDirection>> DefaultSortInit() {
        return [
            KeyValuePair.Create("Kind", EntrySortDirection.Ascending),
            KeyValuePair.Create("Name", EntrySortDirection.Ascending)
        ];
    }

    public int PageSize { get; set; } = 500;
    public int ListingEntryMax { get; set; } = 10000;
    public EntryStreamGuiOptions Stream { get; set; } = new();
}
