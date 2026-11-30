extern alias FileSystem;
using Azure.Core.Pipeline;
using Brows.Composition;
using Brows.Panels;
using Brows.Providers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using FileSystemProvider = FileSystem::Brows.FileSystemProvider;
using FileSystemProviderFactory = FileSystem::Brows.FileSystemProviderFactory;

namespace Brows.Commands;

[TestFixture]
internal sealed class CopyTest {
    private static ICommand Command() {
        var type = typeof(AzureStorageProvider).Assembly.GetType("Brows.Commands.Copy");
        Assert.That(type, Is.Not.Null, "Azure Storage must expose the Copy command.");
        var command = (ICommand)Activator.CreateInstance(type, nonPublic: true);
        var framework = typeof(ICommand).Assembly;
        var cliType = framework.GetType("Brows.Commands.CommandCliProvider", throwOnError: true);
        typeof(Command).GetProperty("CommandCliProvider", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(command, Activator.CreateInstance(cliType, nonPublic: true));
        return command;
    }

    private static TestCommandContext Context(AzureStorageProvider azure, FileSystemProvider files,
        params AzureStorageItem[] selected) {
        var source = new TestCommandSource();
        foreach (var item in selected) {
            source.Items.Add(new AzureStorageEntry(azure, item));
        }
        var active = new TestPanel { Column = 0, Provider = azure };
        var exports = typeof(AzureStorageProvider).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(IProvideIO).IsAssignableFrom(type));
        foreach (var type in exports) {
            active.Services.Add((IProviderExport)Activator.CreateInstance(type, nonPublic: true));
        }
        var passive = new TestPanel {
            Column = 1,
            Provider = files,
            Services = { new FileSystemProvider.CopyProvidedIO() }
        };
        return new TestCommandContext {
            Line = new TestCommandLine { Input = "c n", Command = "AzureStorage_Copy", Parameter = "n" },
            Panels = { Panels = { active, passive } },
            Source = source
        };
    }

    private static void WithProviders(bool blob,
        Action<AzureStorageProvider, FileSystemProvider, string, Handler> work) {
        using var handler = new Handler();
        using var http = new HttpClient(handler);
        var location = new AzureStorageLocation(blob, "acctdemo", "documents", "folder/");
        var session = new AzureStorageSession();
        session.Store(location, "sv=test&sig=SYNTHETICSIG");
        var factory = new AzureStorageProviderFactory(new AzureStorageReader(new HttpClientTransport(http))) {
            Session = session
        };
        using var azure = new AzureStorageProvider(factory, location);
        var root = Path.Combine(Path.GetTempPath(), "brows-azure-copy-" + Guid.NewGuid().ToString("N"));
        try {
            var directory = Directory.CreateDirectory(root);
            using var files = new FileSystemProvider(
                new FileSystemProviderFactory(), directory, caseSensitive: false, initialCapacity: 0);
            work(azure, files, root, handler);
        }
        finally {
            if (Directory.Exists(root)) {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TriggeredWork_NextCopiesSelectedFilesToFileSystem(bool blob) {
        WithProviders(blob, (azure, files, root, handler) => {
            var kind = blob ? AzureStorageKind.Blob : AzureStorageKind.File;
            var context = Context(azure, files,
                new AzureStorageItem("first", "first.txt", kind, "folder/first.txt", Length: 4),
                new AzureStorageItem("second", "second.txt", kind, "folder/second.txt", Length: 4));
            var result = Command().TriggeredWork(context);
            using (Assert.EnterMultipleScope()) {
                Assert.That(result, Is.True);
                Assert.That(Directory.GetFiles(root).Select(Path.GetFileName),
                    Is.EquivalentTo(new[] { "first.txt", "second.txt" }));
                Assert.That(File.ReadAllBytes(Path.Combine(root, "first.txt")),
                    Is.EqualTo(new byte[] { 0, 1, 2, 255 }));
                Assert.That(File.ReadAllBytes(Path.Combine(root, "second.txt")),
                    Is.EqualTo(new byte[] { 0, 1, 2, 255 }));
                Assert.That(handler.Paths,
                    Is.EqualTo(new[] { "/documents/folder/first.txt", "/documents/folder/second.txt" }));
                Assert.That(handler.Ranges, Is.All.Null, "Copy must download complete files without a preview limit.");
            }
        });
    }

    [Test]
    public void TriggeredWork_CanceledCopyDoesNotReadOrWrite() {
        WithProviders(blob: true, (azure, files, root, handler) => {
            var context = Context(azure, files,
                new AzureStorageItem("first", "first.txt", AzureStorageKind.Blob, "folder/first.txt", Length: 4));
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            context.Token = cancellation.Token;
            var command = Command();
            Assert.That(() => command.TriggeredWork(context), Throws.InstanceOf<OperationCanceledException>());
            using (Assert.EnterMultipleScope()) {
                Assert.That(Directory.GetFiles(root), Is.Empty);
                Assert.That(handler.Paths, Is.Empty);
            }
        });
    }

    [Test]
    public void TriggeredWork_DeniedDownloadDoesNotPublishFiles() {
        WithProviders(blob: true, (azure, files, root, handler) => {
            handler.StatusCode = HttpStatusCode.Forbidden;
            var context = Context(azure, files,
                new AzureStorageItem("first", "first.txt", AzureStorageKind.Blob, "folder/first.txt", Length: 4));
            var command = Command();
            Assert.That(() => command.TriggeredWork(context), Throws.InstanceOf<IOException>());
            using (Assert.EnterMultipleScope()) {
                Assert.That(Directory.GetFiles(root), Is.Empty);
                Assert.That(handler.Paths, Is.EqualTo(new[] { "/documents/folder/first.txt" }));
                Assert.That(azure.Status, Is.EqualTo("Access denied"));
            }
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TriggeredWork_NoSelectedFilesDoesNotReadOrWrite(bool folder) {
        WithProviders(blob: true, (azure, files, root, handler) => {
            var selected = folder
                ? new[] { AzureStorageItem.Folder(azure.Location, "child", AzureStorageKind.Prefix) }
                : Array.Empty<AzureStorageItem>();
            var result = Command().TriggeredWork(Context(azure, files, selected));
            using (Assert.EnterMultipleScope()) {
                Assert.That(result, Is.False);
                Assert.That(Directory.GetFiles(root), Is.Empty);
                Assert.That(handler.Paths, Is.Empty);
            }
        });
    }

    private sealed class Handler : HttpMessageHandler {
        internal List<string> Paths { get; } = [];
        internal List<string> Ranges { get; } = [];
        internal HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            Paths.Add(request.RequestUri.AbsolutePath);
            Ranges.Add(request.Headers.Range?.ToString());
            return Task.FromResult(new HttpResponseMessage(StatusCode) {
                Content = new ByteArrayContent([0, 1, 2, 255])
            });
        }
    }
}
