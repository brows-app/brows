using Brows.Export;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureStorageBookmark : IBookmark, IProviderExport<AzureStorageProvider> {
    Task<bool> IBookmark.Work(IReadOnlyList<KeyValuePair<string, string>> existing,
                              IList<KeyValuePair<string, string>> added,
                              IProvider target,
                              IOperationProgress progress,
                              CancellationToken token) {
        if (target is not AzureStorageProvider provider) {
            return Task.FromResult(false);
        }
        var alreadyBookmarked = existing.Any(item => item.Value == provider.ID);
        if (alreadyBookmarked) {
            return Task.FromResult(false);
        }
        var location = provider.Location;
        var parts = new List<string> { location.Host };
        if (location.Resource is not null) {
            parts.Add(location.Resource);
        }
        if (location.Path.Length > 0) {
            parts.AddRange(location
                .Path[..^1]
                .Split('/')
                .Select(name => name.Length == 0 ? "(empty)" : name));
        }
        for (var i = parts.Count - 1; i >= 0; i--) {
            var key = string.Join("/", parts.Skip(i));
            var keyExists = existing.Any(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
            if (!keyExists) {
                added.Add(KeyValuePair.Create(key, provider.ID));
                return Task.FromResult(true);
            }
        }
        return Task.FromResult(false);
    }
}
