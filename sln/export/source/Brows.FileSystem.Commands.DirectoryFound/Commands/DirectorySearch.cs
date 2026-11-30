using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Brows.Commands;

internal sealed class DirectorySearch {
    private readonly SemaphoreSlim Gate = new(1, 1);

    private Func<IEnumerable<DirectoryInfo>> Directories { get; }

    private static IEnumerable<DirectoryInfo> EnumerateDirectories() {
        var options = new EnumerationOptions {
            AttributesToSkip = FileAttributes.Offline | FileAttributes.ReparsePoint | FileAttributes.System,
            IgnoreInaccessible = true,
            RecurseSubdirectories = true,
            ReturnSpecialDirectories = false
        };
        foreach (var drive in DriveInfo.GetDrives()) {
            if (!drive.IsReady) {
                continue;
            }
            var entries = drive.RootDirectory.EnumerateDirectories("*", options).GetEnumerator();
            using (entries) {
                while (true) {
                    DirectoryInfo entry;
                    try {
                        if (!entries.MoveNext()) {
                            break;
                        }
                        entry = entries.Current;
                    }
                    catch (IOException) {
                        break;
                    }
                    catch (UnauthorizedAccessException) {
                        break;
                    }
                    yield return entry;
                }
            }
        }
    }

    internal DirectorySearch(Func<IEnumerable<DirectoryInfo>> directories = null) {
        Directories = directories ?? EnumerateDirectories;
    }

    internal async IAsyncEnumerable<DirectoryInfo> Read(
        string input, int maximum, [EnumeratorCancellation] CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (maximum <= 0) {
            yield break;
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var cancellation = lifetime.Token;
        var channel = Channel.CreateBounded<DirectoryInfo>(new BoundedChannelOptions(32) {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });
        _ = Task.Run(cancellationToken: CancellationToken.None, function: async () => {
            var entered = false;
            var error = default(Exception);
            try {
                await Gate.WaitAsync(cancellation).ConfigureAwait(false);
                entered = true;
                cancellation.ThrowIfCancellationRequested();
                using var directories = Directories().GetEnumerator();
                var count = 0;
                var pattern = "*" + input + "*";
                while (true) {
                    cancellation.ThrowIfCancellationRequested();
                    if (!directories.MoveNext()) {
                        break;
                    }
                    var directory = directories.Current;
                    var matches = FileSystemName.MatchesSimpleExpression(pattern, directory.Name, ignoreCase: true);
                    if (!matches) {
                        continue;
                    }
                    await channel.Writer.WriteAsync(directory, cancellation).ConfigureAwait(false);
                    if (++count >= maximum) {
                        break;
                    }
                }
            }
            catch (Exception ex) {
                error = ex;
            }
            finally {
                if (entered) {
                    Gate.Release();
                }
                channel.Writer.TryComplete(error);
            }
        });
        try {
            var count = 0;
            var results = channel.Reader.ReadAllAsync(cancellation);
            await foreach (var result in results) {
                cancellation.ThrowIfCancellationRequested();
                if (count == 16) {
                    /* 
                     * Give the UI dispatcher time to process keyboard input between batches. 
                     */
                    await Task.Delay(1, cancellation);
                    count = 0;
                }
                yield return result;
                count++;
            }
        }
        finally {
            lifetime.Cancel();
        }
    }
}
