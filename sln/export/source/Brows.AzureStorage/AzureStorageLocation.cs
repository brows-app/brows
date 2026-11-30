using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Brows;

internal sealed record AzureStorageLocation(bool Blob, string Account, string Resource, string Path) {
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    internal string Host => Account + (Blob ? ".blob" : ".file") + ".core.windows.net";
    internal string BaseId => $"https://{Host}/";
    internal string EncodedPath => Resource is null ? "" : Escape(Resource) + "/" + EscapePath(Path);
    internal string Id => BaseId + EncodedPath;
    internal string Parent {
        get {
            if (Resource is null) {
                return null;
            }
            if (Path.Length == 0) {
                return BaseId;
            }
            return Id[..(Id.LastIndexOf('/', Id.Length - 2) + 1)];
        }
    }

    internal static string Escape(string part) {
        return part is "." or ".." ? part.Replace(".", "%2E") : Uri.EscapeDataString(part).Replace("%24", "$");
    }

    internal static string EscapePath(string path) {
        return string.Join("/", path.Split('/').Select(Escape));
    }

    internal static bool TryParse(string input, out AzureStorageLocation location) {
        location = null;
        var inputIsInvalid = input is null || input.Any(char.IsControl) || input.IndexOfAny(['?', '#']) >= 0;
        if (inputIsInvalid) {
            return false;
        }
        var parts = input.Split('/');
        var schemeIsInvalid = parts.Length < 3 || parts[1] != "" ||
            !string.Equals(parts[0], "https:", StringComparison.OrdinalIgnoreCase);
        if (schemeIsInvalid) {
            return false;
        }
        var endpoint = Regex.Match(
            input: parts[2],
            pattern: @"\A(?<account>[a-z0-9]{3,24})\.(?<service>blob|file)\.core\.windows\.net(?::443)?\z",
            options: RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!endpoint.Success) {
            return false;
        }
        var blob = string.Equals(endpoint.Groups["service"].Value, "blob", StringComparison.OrdinalIgnoreCase);
        var components = parts.Skip(3).ToList();
        var hasTrailingSeparator = components.Count > 0 && components[^1] == "";
        if (hasTrailingSeparator) {
            components.RemoveAt(components.Count - 1);
        }
        try {
            for (var i = 0; i < components.Count; i++) {
                var raw = components[i];
                if (Regex.IsMatch(raw, "%(?![0-9a-fA-F]{2})")) {
                    return false;
                }
                StrictUtf8.GetByteCount(raw);
                var value = Regex.Replace(raw, "(?:%[0-9a-fA-F]{2})+", match =>
                    StrictUtf8.GetString(Convert.FromHexString(match.Value.Replace("%", ""))));
                var componentIsInvalid =
                    value.Contains('/') ||
                    (!blob && (value.Contains('\\') || value is "." or ".." or ""));
                if (componentIsInvalid) {
                    return false;
                }
                components[i] = value;
            }
        }
        catch (ArgumentException) {
            return false;
        }
        var resource = components.FirstOrDefault();
        var resourceIsInvalid =
            resource is not null &&
            !(blob && resource is "$root" or "$logs" or "$web") &&
            !Regex.IsMatch(resource, @"\A(?=.{3,63}\z)[a-z0-9]+(?:-[a-z0-9]+)*\z");
        if (resourceIsInvalid) {
            return false;
        }
        location = new(
            Blob: blob,
            Account: endpoint.Groups["account"].Value.ToLowerInvariant(),
            Resource: resource,
            Path: components.Count < 2 ? "" : string.Join("/", components.Skip(1)) + "/");
        return true;
    }

    internal string LeafId(string key) {
        /*
         * Keep private entry identities distinct from like-named navigable blob prefixes.
         */
        var kind = Blob ? "azblob-item" : "azfile-item";
        return $"{kind}://{Account}/{Resource}/{EscapePath(key)}";
    }

    public override string ToString() {
        return Id;
    }
}
