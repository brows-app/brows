using System.Collections.Generic;

namespace Brows.Commands;

internal sealed class Copy : CopyIO {
    protected sealed override Type Provider { get; } = typeof(AzureStorageProvider);
    protected sealed override IEnumerable<Type> Source { get; } = [typeof(AzureStorageEntry)];
}
