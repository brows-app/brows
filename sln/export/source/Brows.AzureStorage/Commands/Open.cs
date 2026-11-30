using Brows.Exports;
using Domore.Conf.Cli;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Brows.Commands;

internal sealed class Open : AzureStorageCommand<Open.Parameter> {
    private static readonly string SessionId = Guid.NewGuid().ToString("N");

    private async Task<bool> Download(AzureStorageEntry entry, IOperationProgress progress,
        CancellationToken cancellation) {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
            entry.Provider.LifetimeToken, cancellation);
        var token = lifetime.Token;
        var read = await entry.Provider.Read(entry.Item, null, token);
        await using var content = read.Content;
        AzureStorageTemp.Acquire(SessionId);
        var directory = Path.Combine(AzureStorageTemp.SessionDirectory(SessionId), Guid.NewGuid().ToString("N"));
        var extension = Path.GetExtension(entry.Name);
        var extensionIsInvalid =
            extension.Length > 17 ||
            !extension.Skip(1).All(c =>
                char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
        if (extensionIsInvalid) {
            extension = "";
        }
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + extension);
        var opened = false;
        try {
            var file = new FileStream(
                path: path,
                mode: FileMode.CreateNew,
                access: FileAccess.Write,
                share: FileShare.None,
                bufferSize: 81920,
                useAsync: true);
            await using (file) {
                progress.Change(data: entry.Name, addTarget: read.Length);
                var buffer = new byte[81920];
                var count = await content.ReadAsync(buffer, token);
                var hasContent = count > 0;
                while (hasContent) {
                    await file.WriteAsync(buffer.AsMemory(0, count), token);
                    progress.Change(addProgress: count);
                    count = await content.ReadAsync(buffer, token);
                    hasContent = count > 0;
                }
                if (read.Length != file.Length) {
                    throw new IOException("Incomplete download.");
                }
            }
            token.ThrowIfCancellationRequested();
            opened = await Opener.Work(path, token);
            if (!opened) {
                entry.Provider.OpenFailed();
            }
            return opened;
        }
        finally {
            if (!opened) {
                if (File.Exists(path)) {
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                }
                Directory.Delete(directory);
            }
        }
    }

    [ImportRequired]
    internal IAzureStorageOpenDownload Opener { get; set; }

    protected sealed override IEnumerable<Type> Source { get; } = [typeof(AzureStorageEntry)];

    protected sealed override bool Work(Context context) {
        if (!context.GetParameter(out var parameter)) {
            return false;
        }
        if (!context.HasSource(out AzureStorageEntry _, out var entries)) {
            if (!context.HasPanel(out var panel)) {
                return false;
            }
            if (!panel.HasProvider<AzureStorageProvider>(out var provider)) {
                return false;
            }
            if (((IEntryProvider)provider).Observation.Current() is not AzureStorageEntry current) {
                return false;
            }
            entries = [current];
        }
        var snapshot = entries.ToArray();
        var where = parameter.Where ?? CommandContextProvide.ActivePanel;
        return context.Operate(async (progress, token) => {
            var worked = false;
            foreach (var entry in snapshot) {
                worked |= entry.Leaf
                    ? await Download(entry, progress, token)
                    : await context.Provide(entry.ID, where, token);
            }
            return worked;
        });
    }

    public sealed class Parameter {
        [CliArgument]
        public CommandContextProvide? Where { get; set; }
    }
}
