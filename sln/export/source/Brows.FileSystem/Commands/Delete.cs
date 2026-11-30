using Domore.Conf;
using Domore.Conf.Cli;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Brows.Commands;

internal sealed class Delete : FileSystemCommand<Delete.Parameter> {
    private static int ManagedConcurrency { get; } = Math.Max(1, Math.Min(8, Environment.ProcessorCount));

    [ImportOptional]
    internal IDeleteFilesInDirectory NativeService { get; set; }

    protected sealed override IEnumerable<Type> Source { get; } = new[] {
        typeof(FileSystemEntry),
        typeof(FileSystemTreeNode)
    };

    protected sealed override bool Work(Context context) {
        if (context is null) {
            return false;
        }
        if (!context.HasPanel(out var active)) {
            return false;
        }
        if (!context.GetParameter(out var parameter)) {
            return false;
        }
        if (!context.HasSourceFileSystemInfo(out _, out var list)) {
            return false;
        }
        return context.Operate((progress, token) => {
            return parameter.Mode switch {
                Mode.Managed => managedWork(token),
                _ => nativeWork(token),
            };
            async Task<bool> managedWork(CancellationToken token) {
                /*
                 * Delete the selection with a fixed number of workers, so a large selection doesn't start a delete for
                 * every entry at once. A failure doesn't stop the other entries. Every entry's task is kept, so the
                 * WhenAll at the end reports failures as before: the first in selection order.
                 */
                var tasks = new Task[list.Count];
                var prog = new FileSystemOperationProgress(progress);
                var next = -1;
                async Task work() {
                    for (; ; ) {
                        var index = Interlocked.Increment(ref next);
                        if (index >= tasks.Length) {
                            return;
                        }
                        if (token.IsCancellationRequested) {
                            tasks[index] = Task.FromCanceled(token);
                            continue;
                        }
                        var task = FileSystemTask.Delete(list[index], prog, token);
                        tasks[index] = task;
                        try {
                            await task.ConfigureAwait(false);
                        }
                        catch (Exception) {
                            /*
                             * Continue with the next entry. The failure is reported by the WhenAll of every task.
                             */
                        }
                    }
                }
                var workers = new Task[Math.Min(ManagedConcurrency, tasks.Length)];
                for (var i = 0; i < workers.Length; i++) {
                    workers[i] = work();
                }
                await Task.WhenAll(workers).ConfigureAwait(false);
                await Task.WhenAll(tasks).ConfigureAwait(false);
                return tasks.Length > 0;
            }
            async Task<bool> nativeWork(CancellationToken token) {
                var service = NativeService;
                if (service is null) {
                    return false;
                }
                var groups = list.GroupBy(info => Path.GetDirectoryName(info.FullName));
                foreach (var group in groups) {
                    var names = group.Select(info => info.Name).ToList();
                    await service.Work(names, group.Key, parameter, progress, token);
                }
                return true;
            }
        });
    }

    public enum Mode {
        [Conf("n", "native")]
        [CliDisplayOverride("(n)ative")]
        Native,

        [Conf("m", "managed")]
        [CliDisplayOverride("(m)anaged")]
        Managed
    }

    public sealed class Parameter : IDeleteFilesInDirectoryOptions {
        [Conf("u")]
        public bool? Unrecoverable { get; set; }
        public Mode? Mode { get; set; }
    }
}
