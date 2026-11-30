using Brows.Export;
using Brows.Panels;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Brows.Commands;

[TestFixture]
internal sealed class AzureStorageUrlTest {
    private Mock<IPanel> Panel;
    private TestCommandContext Context;

    [SetUp]
    public void SetUp() {
        Panel = new Mock<IPanel>(MockBehavior.Strict);
        Context = new TestCommandContext { Panels = { Panels = { Panel.Object } } };
    }

    [TestCase("https://acctdemo.blob.core.windows.net", "https://acctdemo.blob.core.windows.net/")]
    [TestCase("https://acctdemo.file.core.windows.net/", "https://acctdemo.file.core.windows.net/")]
    [TestCase(
        "HTTPS://ACCTDEMO.BLOB.CORE.WINDOWS.NET:443/logs/Reports",
        "https://acctdemo.blob.core.windows.net/logs/Reports/")]
    [TestCase(
        "https://acctdemo.blob.core.windows.net/logs/a b/../",
        "https://acctdemo.blob.core.windows.net/logs/a%20b/%2E%2E/")]
    [TestCase(
        "https://acctdemo.file.core.windows.net/share/Dir.",
        "https://acctdemo.file.core.windows.net/share/Dir./")]
    public void ArbitraryWork_StorageUrlOpensActivePanel(string input, string expected) {
        using var cancellation = new CancellationTokenSource();
        Context.Token = cancellation.Token;
        Context.Input = input;
        Panel.Setup(panel => panel.Provide(expected, cancellation.Token)).ReturnsAsync(true);

        var worked = ((ICommand)new AzureStorageUrl()).ArbitraryWork(Context);

        Assert.That(worked, Is.True);
        Panel.Verify(panel => panel.Provide(expected, cancellation.Token), Times.Once);
        Panel.VerifyNoOtherCalls();
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("https://example.com/")]
    [TestCase("https://acctdemo.queue.core.windows.net/")]
    [TestCase("https://acctdemo.blob.core.windows.net.evil.invalid/")]
    [TestCase("https://acctdemo.blob.core.windows.net/logs/?sig=secret")]
    [TestCase("http://acctdemo.blob.core.windows.net/")]
    [TestCase("azblob://acctdemo/logs/")]
    [TestCase("azfile://acctdemo/share/")]
    public void ArbitraryWork_UnrecognizedInputDoesNotNavigate(string input) {
        Context.Input = input;

        var worked = ((ICommand)new AzureStorageUrl()).ArbitraryWork(Context);

        Assert.That(worked, Is.False);
        Panel.VerifyNoOtherCalls();
    }

    [Test]
    public void ArbitraryWork_NullContextReturnsFalse() {
        var worked = ((ICommand)new AzureStorageUrl()).ArbitraryWork(null);

        Assert.That(worked, Is.False);
    }

    [Test]
    public void ArbitraryWork_NavigationFailureReturnsFalse() {
        const string url = "https://acctdemo.blob.core.windows.net/";
        Context.Input = url;
        Panel.Setup(panel => panel.Provide(url, CancellationToken.None)).ReturnsAsync(false);

        var worked = ((ICommand)new AzureStorageUrl()).ArbitraryWork(Context);

        Assert.That(worked, Is.False);
        Panel.Verify(panel => panel.Provide(url, CancellationToken.None), Times.Once);
    }

    [TestCase("https://acctdemo.blob.core.windows.net/logs/hello%20world/")]
    [TestCase("https://acctdemo.file.core.windows.net/")]
    public async Task ArbitraryWork_OpensUrlStoredByBookmark(string url) {
        Assert.That(AzureStorageLocation.TryParse(url, out var location), Is.True);
        using var provider = new AzureStorageProvider(new AzureStorageProviderFactory(), location);
        IBookmark bookmark = new AzureStorageBookmark();
        var added = new List<KeyValuePair<string, string>>();
        var stored = await bookmark.Work([], added, provider, null, CancellationToken.None);
        Assert.That(stored, Is.True);
        var value = added.Single().Value;
        Assert.That(value, Is.EqualTo(url));
        Context.Input = value;
        Panel.Setup(panel => panel.Provide(url, CancellationToken.None)).ReturnsAsync(true);

        var worked = ((ICommand)new AzureStorageUrl()).ArbitraryWork(Context);

        Assert.That(worked, Is.True);
        Panel.Verify(panel => panel.Provide(url, CancellationToken.None), Times.Once);
    }
}
