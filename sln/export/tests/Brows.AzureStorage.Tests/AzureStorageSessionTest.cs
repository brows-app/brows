namespace Brows;

[TestFixture]
internal sealed class AzureStorageSessionTest {
    private const string Sas = "sv=test&sig=SYNTHETICSIG%2B%3D";
    private static readonly AzureStorageLocation Location = new(Blob: true, "acctdemo", "logs", "nested/");

    internal const string ConnectionString =
        "DefaultEndpointsProtocol=https;AccountName=acctdemo;AccountKey=c3ludGhldGljLWFjY291bnQta2V5";

    [TestCase(true, "c3ludGhldGljLWFjY291bnQta2V5")]
    [TestCase(false, "c3ludGhldGljLWFjY291bnQta2V5")]
    [TestCase(true, "++//AA==")]
    public void Store_RecognizesBareAccountKey(bool blob, string input) {
        var session = new AzureStorageSession();
        var location = Location with { Blob = blob };

        var credential = session.Store(location, input);

        Assert.That(credential, Is.Not.Null);
        using (Assert.EnterMultipleScope()) {
            Assert.That(credential.Sas, Is.Null);
            Assert.That(credential.SharedKey.AccountName, Is.EqualTo(location.Account));
            Assert.That(session.Find(location with { Resource = "another" }), Is.SameAs(credential));
            Assert.That(session.Find(location with { Account = "other" }), Is.Null);
        }
    }

    [TestCase("invalid-base64")]
    [TestCase("abcd=")]
    [TestCase("====")]
    [TestCase("c3lu dGhldGlj")]
    [TestCase("c3ludGhldGlj\n")]
    public void Store_InvalidBareKeyPreservesCredential(string input) {
        var session = new AzureStorageSession();
        var previous = session.Store(Location, ConnectionString);

        Assert.That(session.Store(Location, input), Is.Null);
        Assert.That(session.Find(Location), Is.SameAs(previous));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Store_RecognizesConnectionStringAndReusesAccountCredential(bool blob) {
        var session = new AzureStorageSession();
        var location = Location with { Blob = blob };

        var credential = session.Store(location, ConnectionString);

        Assert.That(credential, Is.Not.Null);
        using (Assert.EnterMultipleScope()) {
            Assert.That(credential.Sas, Is.Null);
            Assert.That(credential.SharedKey.AccountName, Is.EqualTo("acctdemo"));
            Assert.That(session.Find(location with { Resource = "another" }), Is.SameAs(credential));
            Assert.That(session.Find(location with { Account = "other" }), Is.Null);
            Assert.That(session.Find(location with { Blob = !blob }), Is.Null);
        }
        session.Invalidate(location, credential);
        Assert.That(session.Find(location), Is.Null);
    }

    [TestCase("AccountName=other;AccountKey=c3ludGhldGlj")]
    [TestCase("AccountName=acctdemo;AccountKey=invalid-base64")]
    [TestCase("DefaultEndpointsProtocol=http;AccountName=acctdemo;AccountKey=c3ludGhldGlj")]
    public void Store_RejectsInvalidConnectionStringAndPreservesCredential(string input) {
        var session = new AzureStorageSession();
        var credential = session.Store(Location, ConnectionString);
        Assert.That(credential, Is.Not.Null);

        var rejected = session.Store(Location, input);

        using (Assert.EnterMultipleScope()) {
            Assert.That(rejected, Is.Null);
            Assert.That(session.Find(Location), Is.SameAs(credential));
        }
    }

    [Test]
    public void Store_ResourceSasTakesPrecedenceOverAccountKey() {
        var session = new AzureStorageSession();
        var sas = session.Store(Location, Sas);
        var credential = session.Store(Location, ConnectionString);
        Assert.That(credential, Is.Not.Null);
        using (Assert.EnterMultipleScope()) {
            Assert.That(credential.SharedKey.AccountName, Is.EqualTo(Location.Account));
            Assert.That(credential.Sas, Is.Null);
            Assert.That(session.Find(Location), Is.SameAs(sas));
            Assert.That(session.Find(Location with { Resource = "other" }), Is.SameAs(credential));
            Assert.That(session.Find(Location with { Account = "other" }), Is.Null);
        }
        session.Invalidate(Location, credential);
        Assert.That(session.Find(Location), Is.SameAs(sas));
        Assert.That(session.Find(Location with { Resource = "other" }), Is.Null);
    }

    [TestCase("AccountName=other;AccountKey=c3ludGhldGlj")]
    [TestCase("AccountName=acctdemo;AccountKey=invalid-base64")]
    [TestCase("DefaultEndpointsProtocol=http;AccountName=acctdemo;AccountKey=c3ludGhldGlj")]
    [TestCase("AccountName=acctdemo;SharedAccessSignature=sv=test&sig=synthetic")]
    [TestCase("not a connection string")]
    [TestCase("")]
    [TestCase(null)]
    public void Store_InvalidConnectionStringLeavesCacheEmpty(string input) {
        var session = new AzureStorageSession();
        Assert.That(session.Store(Location, input), Is.Null);
        Assert.That(session.Find(Location), Is.Null);
    }

    [TestCase(";BlobEndpoint=https://foreign.blob.core.windows.net/")]
    [TestCase(";FileEndpoint=https://foreign.file.core.windows.net/")]
    [TestCase(";EndpointSuffix=core.usgovcloudapi.net")]
    public void Store_MismatchedEndpointPreservesCachedCredential(string suffix) {
        var session = new AzureStorageSession();
        var credential = session.Store(Location, ConnectionString);
        Assert.That(credential, Is.Not.Null);
        Assert.That(session.Store(Location, ConnectionString + suffix), Is.Null);
        Assert.That(session.Find(Location), Is.SameAs(credential));
    }

    [Test]
    public void Store_RestrictsScopedCredentialAndProtectsReplacement() {
        var session = new AzureStorageSession();
        var root = Location with { Resource = null, Path = "" };
        var accountCredential = session.Store(root, Sas);
        var resourceCredential = session.Store(Location, "https://" + Location.Host + "/logs?" + Sas);
        Assert.That(resourceCredential, Is.Not.Null);
        using (Assert.EnterMultipleScope()) {
            Assert.That(session.Find(Location), Is.SameAs(resourceCredential));
            Assert.That(session.Find(Location with { Resource = "other" }), Is.SameAs(accountCredential));
            Assert.That(session.Find(Location with { Blob = false }), Is.Null);
            Assert.That(session.Find(Location with { Account = "other" }), Is.Null);
        }
        var replacement = session.Store(Location, "?" + Sas);
        session.Invalidate(Location, resourceCredential);
        Assert.That(session.Find(Location), Is.SameAs(replacement));
        session.Invalidate(Location, replacement);
        Assert.That(session.Find(Location), Is.SameAs(accountCredential));
    }

    [TestCase("https://foreign.blob.core.windows.net/logs?")]
    [TestCase("https://acctdemo.blob.core.windows.net/logs-other?")]
    [TestCase("http://acctdemo.blob.core.windows.net/logs?")]
    [TestCase("comp=list&")]
    [TestCase("api-version=1&")]
    [TestCase("sig=duplicate&")]
    public void Store_InvalidInputLeavesCacheEmpty(string prefix) {
        var session = new AzureStorageSession();
        Assert.That(session.Store(Location, prefix + Sas), Is.Null);
        Assert.That(session.Find(Location), Is.Null);
    }
}
