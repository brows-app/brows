namespace Brows;

[TestFixture]
internal sealed class AzureStorageLocationTest {
    [TestCase(
        "https://AcctDemo.blob.core.windows.net/logs/2026/11",
        "https://acctdemo.blob.core.windows.net/logs/2026/11/",
        "https://acctdemo.blob.core.windows.net/logs/2026/")]
    [TestCase(
        "https://acctdemo.blob.core.windows.net/%24logs",
        "https://acctdemo.blob.core.windows.net/$logs/",
        "https://acctdemo.blob.core.windows.net/")]
    [TestCase(
        "https://acctdemo.blob.core.windows.net/web/a b",
        "https://acctdemo.blob.core.windows.net/web/a%20b/",
        "https://acctdemo.blob.core.windows.net/web/")]
    [TestCase(
        "https://acctdemo.blob.core.windows.net/web/x/../",
        "https://acctdemo.blob.core.windows.net/web/x/%2E%2E/",
        "https://acctdemo.blob.core.windows.net/web/x/")]
    [TestCase(
        "https://acctdemo.blob.core.windows.net/web/a//",
        "https://acctdemo.blob.core.windows.net/web/a//",
        "https://acctdemo.blob.core.windows.net/web/a/")]
    [TestCase("https://acctdemo.file.core.windows.net", "https://acctdemo.file.core.windows.net/", null)]
    [TestCase(
        "https://acctdemo.file.core.windows.net/share/Dir.",
        "https://acctdemo.file.core.windows.net/share/Dir./",
        "https://acctdemo.file.core.windows.net/share/")]
    [TestCase(
        "HTTPS://ACCTDEMO.BLOB.CORE.WINDOWS.NET/logs/",
        "https://acctdemo.blob.core.windows.net/logs/",
        "https://acctdemo.blob.core.windows.net/")]
    [TestCase(
        "https://acctdemo.file.core.windows.net:443/share",
        "https://acctdemo.file.core.windows.net/share/",
        "https://acctdemo.file.core.windows.net/")]
    public void TryParse_CanonicalizesAndPreservesParent(string input, string id, string parent) {
        Assert.That(AzureStorageLocation.TryParse(input, out var location), Is.True);
        using (Assert.EnterMultipleScope()) {
            Assert.That(location.Id, Is.EqualTo(id));
            Assert.That(location.Parent, Is.EqualTo(parent));
        }
    }

    [TestCase("https://aa.blob.core.windows.net/")]
    [TestCase("https://acct-demo.blob.core.windows.net/")]
    [TestCase("https://me@acctdemo.blob.core.windows.net/")]
    [TestCase("https://acctdemo.blob.core.windows.net/web?sig=test")]
    [TestCase("https://acctdemo.blob.core.windows.net/web/#fragment")]
    [TestCase("https://acctdemo.blob.core.windows.net/a%2Fb/")]
    [TestCase("https://acctdemo.blob.core.windows.net/web/a%2Fb/")]
    [TestCase("https://acctdemo.blob.core.windows.net/web/%FF/")]
    [TestCase("https://acctdemo.blob.core.windows.net/web/%2/")]
    [TestCase("https://acctdemo.blob.core.windows.net/Web/")]
    [TestCase("https://acctdemo.file.core.windows.net/$logs/")]
    [TestCase("https://acctdemo.file.core.windows.net/web/../")]
    [TestCase("https://acctdemo.file.core.windows.net/web/a%5Cb/")]
    [TestCase("azblob-item://acctdemo/web/a")]
    [TestCase("ftp://host/")]
    [TestCase("azblob://acctdemo/logs/")]
    [TestCase("azfile://acctdemo/share/")]
    [TestCase("http://acctdemo.blob.core.windows.net/logs/")]
    [TestCase("https://acctdemo.blob.core.windows.net:444/logs/")]
    [TestCase("https://user@acctdemo.blob.core.windows.net/logs/")]
    [TestCase("https://acctdemo.blob.core.windows.net.evil.invalid/logs/")]
    [TestCase("https://acctdemo.blob.core.windows.net@evil.invalid/logs/")]
    [TestCase("https://acctdemo.queue.core.windows.net/")]
    [TestCase("https://example.com/")]
    public void TryParse_RejectsInvalidId(string input) {
        Assert.That(AzureStorageLocation.TryParse(input, out _), Is.False);
    }
}
