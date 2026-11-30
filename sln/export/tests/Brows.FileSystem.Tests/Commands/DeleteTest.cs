using Brows.Composition;
using Brows.IO;
using Brows.Operations;
using Brows.Panels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Brows.Commands;

[TestFixture]
internal sealed class DeleteTest {
    private FileSysSandbox Sandbox;
    private DirectoryInfo SourceDirectory;
    private FileSystemProvider Provider;
    private TestCommandSource Source;
    private TestCommandContext Context;
    private Progress Agent;

    private IReadOnlyList<string> SelectFiles(int count) {
        var paths = new List<string>();
        for (var i = 0; i < count; i++) {
            var path = Path.Combine(SourceDirectory.FullName, $"file{i:00}.txt");
            File.WriteAllText(path, "contents");
            Source.Items.Add(new FileSystemEntry(Provider, new FileInfo(path)));
            paths.Add(path);
        }
        return paths;
    }

    private bool Work() {
        var command = new Delete { CommandCliProvider = new CommandCliProvider() };
        return ((ICommand)command).TriggeredWork(Context);
    }

    [SetUp]
    public void SetUp() {
        Sandbox = new();
        SourceDirectory = Directory.CreateDirectory(Path.Combine(Sandbox.Root, "source"));
        Provider = new FileSystemProvider(
            new FileSystemProviderFactory(), SourceDirectory,
            caseSensitive: false, initialCapacity: 0);
        Source = new TestCommandSource();
        Agent = new Progress();
        Context = new TestCommandContext {
            Line = new TestCommandLine { Parameter = "mode=managed" },
            Panels = { Panels = { new TestPanel { Column = 0, Provider = Provider } } },
            Progress = Agent,
            Source = Source
        };
    }

    [TearDown]
    public void TearDown() {
        Agent.Release();
        Provider.Dispose();
        Sandbox.Dispose();
    }

    [Test]
    public async Task Work_ManagedSelection_BoundsDeletesInProgress() {
        var paths = SelectFiles(32);
        Agent.Block();
        var work = Task.Run(Work);
        try {
            await Agent.FirstStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
            /*
             * Each started delete is held open by the blocked progress, so later entries can start only
             * while the selection is not bounded. Give an unbounded loop time to start them.
             */
            await Task.Delay(250);
            Assert.That(Agent.Started, Is.LessThan(paths.Count));
        }
        finally {
            Agent.Release();
        }
        var worked = await work.WaitAsync(TimeSpan.FromSeconds(30));
        using (Assert.EnterMultipleScope()) {
            Assert.That(worked, Is.True);
            Assert.That(paths.Where(File.Exists), Is.Empty);
            Assert.That(Agent.Started, Is.EqualTo(paths.Count));
        }
    }

    [Test]
    public void Work_ManagedSelectionWithLockedFile_DeletesOtherFilesAndThrows() {
        var paths = SelectFiles(12);
        var locked = paths[3];
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None)) {
            Assert.That(() => Work(), Throws.InstanceOf<IOException>());
        }
        using (Assert.EnterMultipleScope()) {
            Assert.That(paths.Where(File.Exists), Is.EqualTo(new[] { locked }));
            Assert.That(Agent.Started, Is.EqualTo(paths.Count));
        }
    }

    private sealed class Progress : IOperationProgress {
        private readonly ManualResetEventSlim Gate = new(initialState: true);
        private int StartedCount;

        internal TaskCompletionSource FirstStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal int Started => Volatile.Read(ref StartedCount);

        internal void Block() {
            Gate.Reset();
        }

        internal void Release() {
            Gate.Set();
        }

        void IOperationProgress.Change(long? addProgress,
                                       long? setProgress,
                                       long? addTarget,
                                       long? setTarget,
                                       string progressString,
                                       string targetString,
                                       string name,
                                       string data,
                                       OperationProgressKind? kind,
                                       string progressFormat,
                                       string targetFormat,
                                       string progressRateFormat,
                                       string progressRateAverageFormat,
                                       IFormatProvider formatProvider) {
            if (addTarget is not null) {
                Interlocked.Increment(ref StartedCount);
                FirstStarted.TrySetResult();
            }
            if (addProgress is not null) {
                Gate.Wait(TimeSpan.FromSeconds(30));
            }
        }

        Task<OperationResult> IOperationProgress.Child(string name,
                                                       OperationDelegate task,
                                                       OperationFailureBehavior failureBehavior,
                                                       CancellationToken cancellationToken) {
            throw new NotSupportedException();
        }

        Task<OperationBatchResult> IOperationProgress.Children<T>(IEnumerable<T> source,
                                                                  Func<T, OperationChild> child,
                                                                  OperationFailureBehavior failureBehavior,
                                                                  CancellationToken cancellationToken) {
            throw new NotSupportedException();
        }
    }
}
