using Brows.Export;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Brows;

[TestFixture]
internal sealed class AzureStorageBookmarkTest {
    [TestCase("https://acctdemo.file.core.windows.net/", "acctdemo.file.core.windows.net")]
    [TestCase("https://acctdemo.blob.core.windows.net/logs/2026/", "2026")]
    [TestCase("https://acctdemo.blob.core.windows.net/logs/hello%20world/", "hello world")]
    public async Task Work_UsesDisplayNameAndCanonicalId(string id, string expectedKey) {
        Assert.That(AzureStorageLocation.TryParse(id, out var location), Is.True);
        using var provider = new AzureStorageProvider(new AzureStorageProviderFactory(), location);
        IBookmark bookmark = new AzureStorageBookmark();
        var added = new List<KeyValuePair<string, string>>();
        Assert.That(await bookmark.Work([], added, provider, null, CancellationToken.None), Is.True);
        Assert.That(added, Is.EqualTo(new[] { KeyValuePair.Create(expectedKey, id) }));
        Assert.That(await bookmark.Work(added, [], provider, null, CancellationToken.None), Is.False);
    }

    [Test]
    public async Task Work_CollisionPrependsParent() {
        var parsed = AzureStorageLocation.TryParse("https://acctdemo.blob.core.windows.net/logs/2026/", out var location);
        Assert.That(parsed, Is.True);
        using var provider = new AzureStorageProvider(new AzureStorageProviderFactory(), location);
        IBookmark bookmark = new AzureStorageBookmark();
        var added = new List<KeyValuePair<string, string>>();
        await bookmark.Work([KeyValuePair.Create("2026", "another")], added, provider, null, CancellationToken.None);
        Assert.That(added, Is.EqualTo(new[] { KeyValuePair.Create("logs/2026", location.Id) }));
    }
}
