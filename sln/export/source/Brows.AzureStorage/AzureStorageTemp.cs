using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Brows;

/*
 * Holds the temporary files that contain the downloads opened by external applications.
 * A live owner holds an open handle to its marker file. Cleanup can therefore distinguish an
 * active session from a stale marker left behind after a crash.
 */
internal static class AzureStorageTemp {
    private static readonly Lock Locker = new();
    private static readonly Dictionary<string, OwnerLease> Owners = new(StringComparer.OrdinalIgnoreCase);

    private static void Release(OwnerLease lease, string root) {
        try {
            lease.Stream.Dispose();
        }
        catch (Exception) {
        }
        TryRemoveOwnedDirectory(root, lease.Directory, lease.SessionId);
    }

    private static void TryRemoveOwnedDirectory(string root, string directory, string sessionId) {
        try {
            var pathIsUnderRoot = IsUnder(root, directory);
            var directoryExists = Directory.Exists(directory);
            var directoryIsInvalid = pathIsUnderRoot == false || directoryExists == false;
            if (directoryIsInvalid) {
                return;
            }
            var info = new DirectoryInfo(directory);
            var directoryIsLink = (info.Attributes & FileAttributes.ReparsePoint) != 0;
            if (directoryIsLink) {
                return;
            }
            var owner = Path.Combine(directory, OwnerFileName);
            var ownerExists = File.Exists(owner);
            var ownerIsNotOurs = ownerExists == false || File.ReadAllText(owner, Encoding.UTF8) != sessionId;
            if (ownerIsNotOurs) {
                return;
            }
            RemoveDownloadedFiles(directory);
        }
        catch (Exception) {
            /*
             * A viewer may still have a message open. Cleanup will retry after the retention period.
             */
        }
    }

    private static void TryRemove(string directory) {
        try {
            RemoveDownloadedFiles(directory);
        }
        catch (IOException) {
            /*
             * A file that is still open stays until a later cleanup.
             */
        }
        catch (UnauthorizedAccessException) {
        }
    }

    private static void RemoveDownloadedFiles(string directory) {
        // Downloads are read-only. Skip links when clearing attributes on owned files.
        var options = new EnumerationOptions {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        foreach (var file in Directory.EnumerateFiles(directory, "*", options)) {
            var attributes = File.GetAttributes(file);
            var fileIsReadOnly = (attributes & FileAttributes.ReadOnly) != 0;
            if (fileIsReadOnly) {
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
            }
        }
        Directory.Delete(directory, recursive: true);
    }

    private static bool IsOwned(string directory) {
        var owner = Path.Combine(directory, OwnerFileName);
        try {
            using var stream = new FileStream(owner, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (FileNotFoundException) {
            return false;
        }
        catch (IOException) {
            return true;
        }
        catch (UnauthorizedAccessException) {
            return true;
        }
    }

    private static DirectoryInfo[] SafeDirectories(string root) {
        try {
            return new DirectoryInfo(root).GetDirectories();
        }
        catch (Exception) {
            return [];
        }
    }

    /*
     * Gets the number of days that an unused temporary directory is retained.
     */
    internal const int RetentionDays = 7;

    /*
     * Gets the name of the file that marks a temporary directory as in use.
     */
    internal const string OwnerFileName = "owner.txt";

    /*
     * Gets the root directory that holds the temporary directories of the feature.
     */
    internal static string Root {
        get {
            return Path.Combine(
                Path.GetTempPath(),
                "Brows",
                "AzureStorage");
        }
    }

    internal static string SessionDirectory(string sessionId, string root) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var directory = Path.Combine(root, sessionId);
        if (IsUnder(root, directory) == false) {
            throw new InvalidOperationException("The temporary directory is outside the root of the feature.");
        }
        Directory.CreateDirectory(directory);
        return directory;
    }

    internal static void Clean(string root, DateTime utcNow) {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if (Directory.Exists(root) == false) {
            return;
        }
        try {
            var rootIsLink = (new DirectoryInfo(root).Attributes & FileAttributes.ReparsePoint) != 0;
            if (rootIsLink) {
                return;
            }
            var cutoff = utcNow.ToUniversalTime().AddDays(-RetentionDays);
            foreach (var directory in SafeDirectories(root)) {
                try {
                    var directoryIsLink = (directory.Attributes & FileAttributes.ReparsePoint) != 0;
                    if (directoryIsLink) {
                        continue;
                    }
                    var marker = Path.Combine(directory.FullName, OwnerFileName);
                    var ownerIsInvalid =
                        !Guid.TryParseExact(directory.Name, "N", out _) ||
                        !File.Exists(marker) ||
                        IsOwned(directory.FullName) ||
                        File.ReadAllText(marker) != directory.Name;
                    if (ownerIsInvalid) {
                        continue;
                    }
                    if (directory.LastWriteTimeUtc > cutoff) {
                        continue;
                    }
                    TryRemove(directory.FullName);
                }
                catch (Exception) {
                    /*
                     * An unreadable temporary directory is left for a later cleanup attempt.
                     */
                }
            }
        }
        catch (Exception) {
            /*
             * Cleanup must not fail feature initialization when its root cannot be inspected.
             */
        }
    }

    internal static void Shutdown(string root) {
        var fullRoot = Path.GetFullPath(root);
        var release = new List<OwnerLease>();
        lock (Locker) {
            foreach (var path in Owners.Keys.ToArray()) {
                if (IsUnder(fullRoot, path)) {
                    release.Add(Owners[path]);
                    Owners.Remove(path);
                }
            }
        }
        foreach (var lease in release) {
            Release(lease, fullRoot);
        }
    }

    /*
     * Returns the directory that holds the temporary files of the specified session, and creates
     * it when it does not exist.
     */
    internal static string SessionDirectory(string sessionId) {
        return SessionDirectory(sessionId, Root);
    }

    internal static void Acquire(string sessionId, string root = null) {
        var directory = SessionDirectory(sessionId, root ?? Root);
        var owner = Path.Combine(directory, OwnerFileName);
        lock (Locker) {
            if (Owners.ContainsKey(directory)) {
                return;
            }
            var stream = new FileStream(owner, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
            try {
                var bytes = Encoding.UTF8.GetBytes(sessionId);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
                Owners.Add(directory, new OwnerLease(directory, sessionId, stream));
            }
            catch {
                stream.Dispose();
                throw;
            }
        }
    }

    /*
     * Returns whether the specified path resolves to a location that is under the specified root.
     */
    internal static bool IsUnder(string root, string path) {
        var rootIsMissing = string.IsNullOrWhiteSpace(root);
        var pathIsMissing = string.IsNullOrWhiteSpace(path);
        var rootOrPathIsMissing = rootIsMissing || pathIsMissing;
        if (rootOrPathIsMissing) {
            return false;
        }
        var fullRoot = Path.GetFullPath(root);
        var fullPath = Path.GetFullPath(path);
        var rootWithSeparator = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase);
    }

    /*
     * Removes temporary directories that are older than the retention period and that no live
     * session owns.
     */
    internal static void Clean() {
        Clean(Root, DateTime.UtcNow);
    }

    internal static void Shutdown() {
        var release = new List<OwnerLease>();
        lock (Locker) {
            release.AddRange(Owners.Values);
            Owners.Clear();
        }
        foreach (var lease in release) {
            var root = Path.GetDirectoryName(lease.Directory);
            if (string.IsNullOrEmpty(root) == false) {
                Release(lease, root);
            }
        }
    }

    private sealed class OwnerLease {
        internal string Directory { get; }
        internal string SessionId { get; }
        internal FileStream Stream { get; }

        internal OwnerLease(string directory, string sessionId, FileStream stream) {
            Directory = directory ?? throw new ArgumentNullException(nameof(directory));
            SessionId = sessionId ?? throw new ArgumentNullException(nameof(sessionId));
            Stream = stream ?? throw new ArgumentNullException(nameof(stream));
        }
    }
}
