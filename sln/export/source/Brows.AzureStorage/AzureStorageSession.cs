using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Brows;

internal sealed class AzureStorageSession : IExportAndKill {
    private readonly ConcurrentDictionary<string, AzureStorageCredential> Credentials = new();

    internal AzureStorageCredential Find(AzureStorageLocation location) {
        Credentials.TryGetValue(location.BaseId + location.Resource, out var credential);
        return credential ?? Credentials.GetValueOrDefault(location.BaseId);
    }

    internal AzureStorageCredential Store(AzureStorageLocation location, string input) {
        var connection = AzureStorageCredential.FromConnectionString(location, input) ??
                         AzureStorageCredential.FromAccountKey(location, input);
        if (connection is not null) {
            Credentials[location.BaseId] = connection;
            return connection;
        }
        var inputIsInvalid = string.IsNullOrEmpty(input) || input.Any(char.IsControl) || input.Contains('#');
        if (inputIsInvalid) {
            return null;
        }
        if (input.Contains("://", StringComparison.Ordinal)) {
            var prefix = "https://" + location.Host;
            var query = input.IndexOf('?');
            var endpointIsInvalid =
                !input.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                query < prefix.Length;
            if (endpointIsInvalid) {
                return null;
            }
            var suffix = input[prefix.Length..query];
            var suffixIsInvalid = suffix.Length > 0 && !suffix.StartsWith('/');
            if (suffixIsInvalid) {
                return null;
            }
            var path = suffix.Length == 0 ? "" : suffix[1..];
            var directory = path.EndsWith('/') ? path : path + "/";
            var pathIsOutsideScope =
                path.Length != 0 &&
                !location.EncodedPath.StartsWith(directory, StringComparison.Ordinal);
            if (pathIsOutsideScope) {
                return null;
            }
            input = input[(query + 1)..];
        }
        else if (input.StartsWith('?')) {
            input = input[1..];
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in input.Split('&')) {
            var pair = field.Split('=', 2);
            var parameterIsInvalid =
                pair.Length != 2 ||
                pair[1].Length == 0 ||
                pair[0].Length == 0 ||
                !pair[0].All(char.IsAsciiLetter) ||
                !names.Add(pair[0]) ||
                pair[0].ToLowerInvariant()
                    is "comp"
                    or "restype"
                    or "marker"
                    or "prefix"
                    or "delimiter"
                    or "maxresults"
                    or "include";
            if (parameterIsInvalid) {
                return null;
            }
        }
        var requiredParametersAreMissing = !names.Contains("sig") || !names.Contains("sv");
        if (requiredParametersAreMissing) {
            return null;
        }
        return Credentials[location.BaseId + location.Resource] = new(input);
    }

    internal void Invalidate(AzureStorageLocation location, AzureStorageCredential credential) {
        Credentials.TryRemove(new(location.BaseId + location.Resource, credential));
        Credentials.TryRemove(new(location.BaseId, credential));
    }

    void IExportAndKill.Kill() {
        Credentials.Clear();
    }
}
