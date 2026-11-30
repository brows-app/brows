using System.Collections.Generic;

namespace Brows;

internal sealed record AzureStoragePage(IReadOnlyList<AzureStorageItem> Items,
                                        string Marker);
