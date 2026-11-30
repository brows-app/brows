using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Brows.Build.Tasks;

/// <summary>
/// Selects the NuGet package files that a plugin deploys in its own directory under brows.export.
/// </summary>
/// <remarks>
/// Compiled by RoslynCodeTaskFactory from export.build.props. A candidate is omitted when the host deploys the same
/// package file or a compatible version of it, or, for a managed file, when an opted-in project reference deploys the
/// same package file. A native file loads only beside its managed caller, so a plugin that ships managed files keeps
/// its own copy of a native one that a referenced plugin also deploys. Version and identity conflicts that cannot
/// share one load context fail the build.
/// </remarks>
public sealed class SelectExportDependencies : Task {
    private static readonly Version NoVersion = new(0, 0, 0, 0);

    private static string FileName(ITaskItem item) {
        return Path.GetFileName(item.ItemSpec);
    }

    private static string FullPath(ITaskItem item) {
        return Path.GetFullPath(item.ItemSpec);
    }

    private static string Describe(ITaskItem item) {
        return $"{item.ItemSpec} ({item.GetMetadata("NuGetPackageId")} {item.GetMetadata("NuGetPackageVersion")})";
    }

    private static ITaskItem Dependency(ITaskItem candidate) {
        var dependency = new TaskItem(candidate);
        dependency.SetMetadata("DestinationFileName", FileName(candidate));
        return dependency;
    }

    private static bool IsNative(ITaskItem item) {
        return string.Equals(item.GetMetadata("AssetType"), "native", StringComparison.OrdinalIgnoreCase);
    }

    private static AssemblyName NameOf(ITaskItem item) {
        try {
            return AssemblyName.GetAssemblyName(item.ItemSpec);
        }
        catch (BadImageFormatException) {
            return null; // A native file.
        }
    }

    private static Version VersionOf(AssemblyName name) {
        return name.Version ?? NoVersion;
    }

    private static bool TokensEqual(AssemblyName a, AssemblyName b) {
        /*
         * Call Enumerable explicitly, so that the comparison never binds to a span overload.
         */
        return Enumerable.SequenceEqual(a.GetPublicKeyToken() ?? [], b.GetPublicKeyToken() ?? []);
    }

    private static Version FileVersionOf(ITaskItem item) {
        var text = FileVersionInfo.GetVersionInfo(item.ItemSpec).FileVersion?.Split(' ')[0];
        return Version.TryParse(text, out var version)
            ? version
            : null;
    }

    private IReadOnlyList<ITaskItem> Select(IEnumerable<ITaskItem> items) {
        /*
         * NuGet selects each package's assets per asset type: the most specific RID group that the package has,
         * or its RID-agnostic assets when it has none.
         */
        var rids = RuntimeIdentifiers.Split([';'], StringSplitOptions.RemoveEmptyEntries);
        var selected = new List<ITaskItem>();
        var groups = items.GroupBy(
            item => item.GetMetadata("NuGetPackageId") + "|" + item.GetMetadata("AssetType"),
            StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups) {
            var chosen = rids
                .Select(rid => group.Where(item => RuntimeIdentifierIs(item, rid)).ToList())
                .FirstOrDefault(match => match.Count > 0);
            chosen ??= [.. group.Where(item => RuntimeIdentifierIs(item, ""))];
            selected.AddRange(chosen);
        }
        return selected;
    }

    private static bool RuntimeIdentifierIs(ITaskItem item, string rid) {
        return string.Equals(item.GetMetadata("RuntimeIdentifier"), rid, StringComparison.OrdinalIgnoreCase);
    }

    private void CompareWithHost(ITaskItem candidate, ITaskItem hostItem) {
        var mine = NameOf(candidate);
        var theirs = NameOf(hostItem);
        var hostSatisfies =
            mine is not null &&
            theirs is not null &&
            TokensEqual(mine, theirs) &&
            VersionOf(theirs) >= VersionOf(mine);
        if (hostSatisfies == false) {
            Log.LogError(
                subcategory: null, errorCode: "BROWS0002", helpKeyword: null, file: null,
                lineNumber: 0, columnNumber: 0, endLineNumber: 0, endColumnNumber: 0,
                message: "{0}: needs {1} ({2}), but the host ships {3} ({4}). Only the host's copy loads. Align " +
                         "the versions with a direct PackageReference or a pin in Directory.Packages.props.",
                messageArgs: [
                    Project,
                    Describe(candidate),
                    mine?.FullName ?? "native",
                    Describe(hostItem),
                    theirs?.FullName ?? "native"]);
            return;
        }
        if (VersionOf(theirs) == VersionOf(mine)) {
            var mineFile = FileVersionOf(candidate);
            var theirsFile = FileVersionOf(hostItem);
            var hostFileIsOlder = mineFile is not null && theirsFile is not null && theirsFile < mineFile;
            if (hostFileIsOlder) {
                Log.LogWarning(
                    subcategory: null, warningCode: "BROWS0003", helpKeyword: null, file: null,
                    lineNumber: 0, columnNumber: 0, endLineNumber: 0, endColumnNumber: 0,
                    message: "{0}: uses {1}, file version {2}, but the host's older file version {3} ({4}) loads " +
                             "instead.",
                    messageArgs: [Project, Describe(candidate), mineFile, theirsFile, Describe(hostItem)]);
            }
        }
        Log.LogMessage(
            MessageImportance.Low,
            "{0}: {1} is supplied by the host's {2}.",
            Project,
            Describe(candidate),
            Describe(hostItem));
    }

    private bool ConflictsWithReference(ITaskItem candidate, IEnumerable<ITaskItem> referencedItems) {
        var mine = NameOf(candidate);
        if (mine is null) {
            return false;
        }
        foreach (var referencedItem in referencedItems) {
            var theirs = NameOf(referencedItem);
            var tokensConflict = theirs is not null && TokensEqual(mine, theirs) == false;
            if (tokensConflict) {
                Log.LogError(
                    subcategory: null, errorCode: "BROWS0005", helpKeyword: null, file: null,
                    lineNumber: 0, columnNumber: 0, endLineNumber: 0, endColumnNumber: 0,
                    message: "{0}: needs {1} ({2}), but a referenced plugin deploys {3} ({4}). One process loads one " +
                             "assembly per name, so both cannot load. Use packages that agree on the assembly's " +
                             "public key token.",
                    messageArgs: [
                        Project,
                        Describe(candidate),
                        mine.FullName,
                        Describe(referencedItem),
                        theirs.FullName]);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Gets or sets the name of the plugin project, used in messages.
    /// </summary>
    [Required]
    public string Project { get; set; }

    /// <summary>
    /// Gets or sets the runtime identifiers to select, most specific first, separated by semicolons.
    /// </summary>
    [Required]
    public string RuntimeIdentifiers { get; set; }

    /// <summary>
    /// Gets or sets the plugin's own package runtime files.
    /// </summary>
    public ITaskItem[] Candidates { get; set; } = [];

    /// <summary>
    /// Gets or sets the package runtime files deployed by the plugin's opted-in project references.
    /// </summary>
    public ITaskItem[] Referenced { get; set; } = [];

    /// <summary>
    /// Gets or sets the package runtime files deployed by the host.
    /// </summary>
    public ITaskItem[] Host { get; set; } = [];

    /// <summary>
    /// Gets the files to copy into the plugin's directory, each with DestinationFileName metadata.
    /// </summary>
    [Output]
    public ITaskItem[] Dependencies { get; private set; } = [];

    /// <summary>
    /// Selects the files to copy.
    /// </summary>
    /// <returns>
    /// True if no error was logged; otherwise, false.
    /// </returns>
    public override bool Execute() {
        var host = Select(Host);
        var referenced = Select(Referenced);
        var hostDeployed = new HashSet<string>(host.Select(FullPath), StringComparer.OrdinalIgnoreCase);
        var referenceDeployed = new HashSet<string>(referenced.Select(FullPath), StringComparer.OrdinalIgnoreCase);
        var hostByName = host
            .GroupBy(FileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var referencedByName = referenced
            .GroupBy(FileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);
        var dependencies = new List<ITaskItem>();
        var nativesAlsoReferenced = new List<ITaskItem>();
        foreach (var group in Select(Candidates).GroupBy(FileName, StringComparer.OrdinalIgnoreCase)) {
            var paths = group.Select(FullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (paths.Count > 1) {
                Log.LogError(
                    subcategory: null, errorCode: "BROWS0001", helpKeyword: null, file: null,
                    lineNumber: 0, columnNumber: 0, endLineNumber: 0, endColumnNumber: 0,
                    message: "{0}: several package files would be copied as {1}: {2}",
                    messageArgs: [Project, group.Key, string.Join(", ", group.Select(Describe))]);
                continue;
            }
            var candidate = group.First();
            if (hostDeployed.Contains(paths[0])) {
                continue;
            }
            if (referenceDeployed.Contains(paths[0])) {
                /*
                 * The resolver finds a managed file in any plugin's directory, but a native file loads only
                 * beside its managed caller or from the host's search paths. A native file that a referenced
                 * plugin also deploys is therefore kept here if this plugin ships a managed file of its own.
                 */
                if (IsNative(candidate)) {
                    nativesAlsoReferenced.Add(candidate);
                }
                continue;
            }
            if (hostByName.TryGetValue(group.Key, out var hostItem)) {
                CompareWithHost(candidate, hostItem);
                continue;
            }
            var conflicts =
                referencedByName.TryGetValue(group.Key, out var referencedItems) &&
                ConflictsWithReference(candidate, referencedItems);
            if (conflicts) {
                continue;
            }
            dependencies.Add(candidate);
        }
        var shipsManaged = dependencies.Any(dependency => IsNative(dependency) == false);
        if (shipsManaged) {
            dependencies.AddRange(nativesAlsoReferenced);
        }
        Dependencies = [.. dependencies.Select(Dependency)];
        return Log.HasLoggedErrors == false;
    }
}
