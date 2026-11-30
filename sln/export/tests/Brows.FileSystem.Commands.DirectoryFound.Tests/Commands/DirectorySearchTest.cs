using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Brows.Commands;

[TestFixture]
internal sealed class DirectorySearchTest {
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    [Test]
    public async Task Read_CapsResultsAndDisposesTraversal() {
        var visited = 0;
        var disposed = false;
        IEnumerable<DirectoryInfo> Directories() {
            try {
                for (var i = 0; i < 1000; i++) {
                    visited++;
                    yield return new DirectoryInfo(Path.Combine(Path.GetTempPath(), "Brows-Match-" + i));
                }
            }
            finally {
                disposed = true;
            }
        }
        var search = new DirectorySearch(Directories);
        var results = new List<string>();
        await foreach (var item in search.Read("brows", 20, CancellationToken.None)) {
            results.Add(item.Name);
        }
        using (Assert.EnterMultipleScope()) {
            Assert.That(results, Has.Count.EqualTo(20));
            Assert.That(results[0], Is.EqualTo("Brows-Match-0"));
            Assert.That(visited, Is.EqualTo(20));
            Assert.That(disposed, Is.True);
        }
    }

    [Test]
    public async Task Read_CancelsWhileTraversingNonMatchingDirectories() {
        using var cancellation = new CancellationTokenSource();
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var visited = 0;
        IEnumerable<DirectoryInfo> Directories() {
            try {
                for (var i = 0; i < 1000; i++) {
                    visited++;
                    if (visited == 10) {
                        cancellation.Cancel();
                    }
                    yield return new DirectoryInfo(Path.Combine(Path.GetTempPath(), "unrelated-" + i));
                }
            }
            finally {
                disposed.TrySetResult();
            }
        }
        var search = new DirectorySearch(Directories);
        await Assert.ThrowsAsync<OperationCanceledException>(async () => {
            await foreach (var item in search.Read("brow", 128, cancellation.Token)) {
                Assert.Fail("No directory should match.");
            }
        });
        await disposed.Task.WaitAsync(Deadline);
        Assert.That(visited, Is.EqualTo(10));
    }

    [Test]
    public async Task Read_DisposingConsumerCancelsBlockedProducerAndAllowsNextSearch() {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var visited = 0;
        IEnumerable<DirectoryInfo> Directories() {
            try {
                for (var i = 0; i < 10000; i++) {
                    if (Interlocked.Increment(ref visited) == 34) {
                        ready.TrySetResult();
                    }
                    yield return new DirectoryInfo(Path.Combine(Path.GetTempPath(), "brow-" + i));
                }
            }
            finally {
                finished.TrySetResult();
            }
        }
        var search = new DirectorySearch(Directories);
        var reader = search.Read("brow", 128, CancellationToken.None).GetAsyncEnumerator();
        try {
            Assert.That(await reader.MoveNextAsync(), Is.True);
            await ready.Task.WaitAsync(Deadline);
            Assert.That(Volatile.Read(ref visited), Is.EqualTo(34));
        }
        finally {
            await reader.DisposeAsync();
        }
        await finished.Task.WaitAsync(Deadline);
        var next = search.Read("brow", 1, CancellationToken.None).GetAsyncEnumerator();
        await using (next) {
            Assert.That(await next.MoveNextAsync().AsTask().WaitAsync(Deadline), Is.True);
            Assert.That(next.Current.Name, Is.EqualTo("brow-0"));
            Assert.That(await next.MoveNextAsync(), Is.False);
        }
    }

    [Test]
    public async Task Read_PreCanceledSearchDoesNotStartTraversal() {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var calls = 0;
        var search = new DirectorySearch(() => {
            calls++;
            return Array.Empty<DirectoryInfo>();
        });
        await Assert.ThrowsAsync<OperationCanceledException>(async () => {
            await foreach (var item in search.Read("brow", 128, cancellation.Token)) {
                Assert.Fail("Canceled searches must not return results.");
            }
        });
        Assert.That(calls, Is.Zero);
    }

    [Test]
    public async Task Read_YieldsToConsumerContextBetweenFullBatches() {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IEnumerable<DirectoryInfo> Directories() {
            for (var i = 0; i < 100; i++) {
                if (i == 33) {
                    ready.TrySetResult();
                }
                yield return new DirectoryInfo(Path.Combine(Path.GetTempPath(), "brow-" + i));
            }
        }
        var search = new DirectorySearch(Directories);
        var reader = search.Read("brow", 100, CancellationToken.None).GetAsyncEnumerator();
        await using (reader) {
            Assert.That(await reader.MoveNextAsync(), Is.True);
            await ready.Task.WaitAsync(Deadline);
            for (var i = 1; i < 16; i++) {
                Assert.That(await reader.MoveNextAsync(), Is.True);
            }
            var context = new PostedContext();
            var previous = SynchronizationContext.Current;
            Task<bool> next;
            try {
                SynchronizationContext.SetSynchronizationContext(context);
                next = reader.MoveNextAsync().AsTask();
            }
            finally {
                SynchronizationContext.SetSynchronizationContext(previous);
            }
            var resume = await context.Posted.Task.WaitAsync(Deadline);
            Assert.That(next.IsCompleted, Is.False);
            resume();
            Assert.That(await next.WaitAsync(Deadline), Is.True);
        }
    }

    [Test]
    public async Task Read_CancelsConsumerAndQueuedSearchWhileNativeEnumerationIsBlocked() {
        using var release = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        using var queuedCancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        IEnumerable<DirectoryInfo> Directories() {
            Interlocked.Increment(ref calls);
            try {
                entered.TrySetResult();
                if (!release.Wait(Deadline)) {
                    throw new TimeoutException();
                }
                yield return new DirectoryInfo(Path.Combine(Path.GetTempPath(), "brow"));
            }
            finally {
                finished.TrySetResult();
            }
        }
        var search = new DirectorySearch(Directories);
        var first = search.Read("brow", 128, cancellation.Token).GetAsyncEnumerator();
        var queued = search.Read("brow", 128, queuedCancellation.Token).GetAsyncEnumerator();
        try {
            var firstMove = first.MoveNextAsync().AsTask();
            await entered.Task.WaitAsync(Deadline);
            var queuedMove = queued.MoveNextAsync().AsTask();
            queuedCancellation.Cancel();
            cancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(async () => await firstMove.WaitAsync(Deadline));
            await Assert.ThrowsAsync<OperationCanceledException>(async () => await queuedMove.WaitAsync(Deadline));
            Assert.That(calls, Is.EqualTo(1));
        }
        finally {
            release.Set();
            await first.DisposeAsync();
            await queued.DisposeAsync();
            await finished.Task.WaitAsync(Deadline);
        }
    }

    private sealed class PostedContext : SynchronizationContext {
        internal TaskCompletionSource<Action> Posted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void Post(SendOrPostCallback callback, object state) {
            Posted.TrySetResult(() => callback(state));
        }
    }
}
