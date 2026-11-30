using Azure.Core.Pipeline;
using Brows.Composition;
using Brows.Conf;
using Brows.Data;
using Brows.Entries;
using Brows.Localization;
using Brows.Panels;
using Brows.Panels.PanelSecrets;
using Brows.Providers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security;
using System.Text;
using System.Threading.Tasks;

namespace Brows;

[TestFixture]
internal sealed class AzureStorageProviderTest {
    [TestCase("https://acctdemo.blob.core.windows.net/", "https://acctdemo.blob.core.windows.net/")]
    [TestCase("https://acctdemo.blob.core.windows.net/logs/Dir/", "https://acctdemo.blob.core.windows.net/logs")]
    [TestCase("https://acctdemo.file.core.windows.net/share/Dir/", "https://acctdemo.file.core.windows.net/share")]
    public async Task Refresh_RequestsSavedSecretAfterSessionEnds(string url, string expectedKey) {
        Assert.That(AzureStorageLocation.TryParse(url, out var location), Is.True);
        using var password = new SecureString();
        foreach (var character in AzureStorageSessionTest.ConnectionString) {
            password.AppendChar(character);
        }
        var secret = new Mock<ISecretPassword>();
        secret.SetupGet(item => item.Password).Returns(() => password.Copy());
        var panel = new Mock<IPanel>();
        panel.Setup(item => item.GetSecret<ISecretPassword>(
            expectedKey, "AzureStorage_Prompt_Secret", It.IsAny<IEnumerable<string>>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(secret.Object);
        var factory = new AzureStorageProviderFactory(new EmptyReader());
        var session = new AzureStorageSession();
        await ImportSandbox.Enter([factory, session], async () => {
            for (var attempt = 0; attempt < 2; attempt++) {
                using var provider = await ((IProviderFactory)factory).CreateFor(
                    id: url, panel: panel.Object, cancellationToken: CancellationToken.None);
                await provider.Refresh(CancellationToken.None);
                Assert.That(session.Find(location)?.SharedKey?.AccountName, Is.EqualTo("acctdemo"));
                ((IExportAndKill)session).Kill();
            }
            panel.Verify(item => item.GetSecret<ISecretPassword>(
                expectedKey, "AzureStorage_Prompt_Secret", It.IsAny<IEnumerable<string>>(),
                It.IsAny<CancellationToken>()), Times.Exactly(2));
        });
    }

    private sealed class EmptyReader : IAzureStorageReader {
        public Task<AzureStoragePage> List(AzureStorageLocation location, AzureStorageCredential credential,
            string marker, int size, CancellationToken token) {
            return Task.FromResult(new AzureStoragePage([], null));
        }

        public Task<AzureStorageRead> Read(AzureStorageLocation location, AzureStorageCredential credential,
            AzureStorageItem item, long? limit, CancellationToken token) {
            throw new NotSupportedException();
        }
    }

    private static HttpResponseMessage Page(string[] containers, string marker = "") {
        var rows = string.Concat(containers.Select(name => $"<Container><Name>{name}</Name><Properties/></Container>"));
        return new(HttpStatusCode.OK) {
            Content = new StringContent($"<EnumerationResults><Containers>{rows}</Containers>" +
                $"<NextMarker>{marker}</NextMarker></EnumerationResults>", Encoding.UTF8, "application/xml")
        };
    }

    [Test]
    public async Task Refresh_TraversesEmptyPageAndRetainsListingAfterFailure() {
        using var handler = new Handler([
            Page(["first"], "one"), Page([], "two"), Page(["last"]),
            Page(["uncommitted"], "three"),
            new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("SYNTHETICSIG") }
        ]);
        using var http = new HttpClient(handler);
        var factory = new AzureStorageProviderFactory(new AzureStorageReader(new HttpClientTransport(http)));
        var session = new AzureStorageSession();
        var location = new AzureStorageLocation(Blob: true, "acctdemo", null, "");
        session.Store(location, "sv=test&sig=SYNTHETICSIG");
        await ImportSandbox.Enter([factory, session, new AzureStorageEntryData.Name(), new AzureStorageEntryData.Kind(),
            new AzureStorageEntryData.Length(), new AzureStorageEntryData.Modified()], async () => {
            using var provider = await ((IProviderFactory)factory).CreateFor(
                id: location.Id,
                panel: new TestPanel(),
                cancellationToken: CancellationToken.None);
            var observation = ((IEntryProvider)provider).Observation;
            await provider.Refresh(CancellationToken.None);
            var first = observation.LookupID(location.Id + "first/");
            Assert.That(first, Is.Not.Null, ((AzureStorageProvider)provider).Status);
            Assert.That(observation.LookupID(location.Id + "last/"), Is.Not.Null);
            await provider.Refresh(CancellationToken.None);
            using (Assert.EnterMultipleScope()) {
                Assert.That(observation.LookupID(location.Id + "first/"), Is.SameAs(first));
                Assert.That(observation.LookupID(location.Id + "uncommitted/"), Is.Null);
                Assert.That(((AzureStorageProvider)provider).Status, Is.EqualTo("Access denied"));
                Assert.That(session.Find(location), Is.Null);
                Assert.That(handler.Calls, Is.EqualTo(5));
            }
        });
    }

    [Test]
    public async Task Begin_RepeatedMarkerKeepsPublishedEntriesAndShowsIncompleteStatus() {
        using var handler = new Handler([Page(["first"], "one"), Page(["second"], "one")]);
        using var http = new HttpClient(handler);
        var factory = new AzureStorageProviderFactory(new AzureStorageReader(new HttpClientTransport(http)));
        var session = new AzureStorageSession();
        var location = new AzureStorageLocation(Blob: true, "acctdemo", null, "");
        session.Store(location, "sv=test&sig=SYNTHETICSIG");
        await ImportSandbox.Enter([factory, session, new AzureStorageEntryData.Name()], async () => {
            using var provider = await ((IProviderFactory)factory).CreateFor(
                id: location.Id,
                panel: new TestPanel(),
                cancellationToken: CancellationToken.None);
            var azure = (AzureStorageProvider)provider;
            var incomplete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            azure.PropertyChanged += (_, args) => {
                var listingIsIncomplete = args.PropertyName == nameof(azure.Status) &&
                    azure.Status.StartsWith("Incomplete");
                if (listingIsIncomplete) {
                    incomplete.TrySetResult();
                }
            };
            provider.Begin();
            await incomplete.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var observation = ((IEntryProvider)provider).Observation;
            using (Assert.EnterMultipleScope()) {
                Assert.That(azure.Status, Does.Contain("Malformed"));
                Assert.That(observation.LookupID(location.Id + "first/"), Is.Not.Null);
                Assert.That(handler.Calls, Is.EqualTo(2));
            }
        });
    }

    [Test]
    [NonParallelizable]
    public async Task Refresh_LimitsDistinctEntriesAndSkipsRemainingPages() {
        using var handler = new Handler([Page(["first", "first", "second", "third"], "more")]);
        using var http = new HttpClient(handler);
        var factory = new AzureStorageProviderFactory(new AzureStorageReader(new HttpClientTransport(http)));
        var session = new AzureStorageSession();
        var location = new AzureStorageLocation(Blob: true, "acctdemo", null, "");
        session.Store(location, "sv=test&sig=SYNTHETICSIG");
        var config = await new ConfigurationFile().File<AzureStorageConfig>().Load(CancellationToken.None);
        var previous = config.ListingEntryMax;
        try {
            config.ListingEntryMax = 2;
            await ImportSandbox.Enter([factory, session, new AzureStorageEntryData.Name()], async () => {
                using var provider = await ((IProviderFactory)factory).CreateFor(
                    id: location.Id,
                    panel: new TestPanel(),
                    cancellationToken: CancellationToken.None);
                await provider.Refresh(CancellationToken.None);
                var observation = ((IEntryProvider)provider).Observation;
                using (Assert.EnterMultipleScope()) {
                    Assert.That(observation.LookupID(location.Id + "first/"), Is.Not.Null);
                    Assert.That(observation.LookupID(location.Id + "second/"), Is.Not.Null);
                    Assert.That(observation.LookupID(location.Id + "third/"), Is.Null);
                    Assert.That(((AzureStorageProvider)provider).Status, Does.Contain("first 2"));
                    Assert.That(handler.Calls, Is.EqualTo(1));
                }
            });
        }
        finally {
            config.ListingEntryMax = previous;
        }
    }

    [TestCase("", "CredentialRejected", "The storage credential was not accepted.")]
    [TestCase("not-a-sas", "CredentialRejected", "The storage credential was not accepted.")]
    [TestCase(null, "CredentialRequired", "Credential required")]
    [TestCase("AccountName=other;AccountKey=c3ludGhldGlj", "CredentialRejected",
        "The storage credential was not accepted.")]
    [TestCase(AzureStorageSessionTest.ConnectionString, "Empty", "Empty")]
    public async Task Refresh_DistinguishesRejectedSecretFromDismissal(
        string input, string statusKey, string expectedStatus) {
        using var password = new SecureString();
        foreach (var character in input ?? "") {
            password.AppendChar(character);
        }
        var secret = new Mock<ISecretPassword>();
        secret.SetupGet(item => item.Password).Returns(password);
        var panel = new Mock<IPanel>();
        panel.Setup(item => item.GetSecret<ISecretPassword>(
            key: "https://acctdemo.blob.core.windows.net/",
            promptFormat: "AzureStorage_Prompt_Secret",
            promptArgs: It.IsAny<IEnumerable<string>>(),
            token: It.IsAny<CancellationToken>()))
            .ReturnsAsync(input is null ? null : secret.Object);
        var translation = new Mock<ITranslationExport>();
        translation.Setup(item => item.Value("AzureStorage_Status_" + statusKey)).Returns(expectedStatus);
        var accepted = input == AzureStorageSessionTest.ConnectionString;
        using var handler = new Handler(accepted ? [Page([])] : []);
        using var http = new HttpClient(handler);
        var factory = new AzureStorageProviderFactory(new AzureStorageReader(new HttpClientTransport(http)));
        var session = new AzureStorageSession();
        var location = new AzureStorageLocation(Blob: true, "acctdemo", null, "");
        await ImportSandbox.Enter([factory, session, translation.Object], async () => {
            using var provider = await ((IProviderFactory)factory).CreateFor(
                id: location.Id,
                panel: panel.Object,
                cancellationToken: CancellationToken.None);
            await provider.Refresh(CancellationToken.None);
            using (Assert.EnterMultipleScope()) {
                Assert.That(((AzureStorageProvider)provider).Status, Is.EqualTo(expectedStatus));
                Assert.That(session.Find(location) is not null, Is.EqualTo(accepted));
                Assert.That(handler.Calls, Is.EqualTo(accepted ? 1 : 0));
            }
            translation.Verify(item => item.Value("AzureStorage_Status_" + statusKey), Times.Once);
            panel.Verify(item => item.GetSecret<ISecretPassword>(
                key: "https://acctdemo.blob.core.windows.net/",
                promptFormat: "AzureStorage_Prompt_Secret",
                promptArgs: It.IsAny<IEnumerable<string>>(),
                token: It.IsAny<CancellationToken>()), Times.Once);
        });
    }

    [TestCase("sv=test&sig=SYNTHETICSIG", false)]
    [TestCase(AzureStorageSessionTest.ConnectionString, true)]
    [TestCase("c3ludGhldGljLWFjY291bnQta2V5", true)]
    public async Task Refresh_PromptAcceptsEitherSecretAndPromptsOnce(string input, bool connectionString) {
        using var password = new SecureString();
        foreach (var character in input) {
            password.AppendChar(character);
        }
        var secret = new Mock<ISecretPassword>();
        secret.SetupGet(item => item.Password).Returns(password);
        var panel = new Mock<IPanel>();
        panel.Setup(item => item.GetSecret<ISecretPassword>(
            key: "https://acctdemo.blob.core.windows.net/",
            promptFormat: "AzureStorage_Prompt_Secret",
            promptArgs: It.IsAny<IEnumerable<string>>(),
            token: It.IsAny<CancellationToken>()))
            .ReturnsAsync(secret.Object);
        using var handler = new Handler([Page([]), Page([])]);
        using var http = new HttpClient(handler);
        var factory = new AzureStorageProviderFactory(new AzureStorageReader(new HttpClientTransport(http)));
        var session = new AzureStorageSession();
        var location = new AzureStorageLocation(Blob: true, "acctdemo", null, "");
        await ImportSandbox.Enter([factory, session], async () => {
            using var provider = await ((IProviderFactory)factory).CreateFor(
                id: location.Id,
                panel: panel.Object,
                cancellationToken: CancellationToken.None);
            await provider.Refresh(CancellationToken.None);
            var credential = session.Find(location);
            Assert.That(credential, Is.Not.Null, ((AzureStorageProvider)provider).Status);
            await provider.Refresh(CancellationToken.None);
            using (Assert.EnterMultipleScope()) {
                Assert.That(credential.SharedKey?.AccountName, Is.EqualTo(connectionString ? location.Account : null));
                Assert.That(credential.Sas?.Signature, Is.EqualTo(connectionString ? null : input));
                Assert.That(session.Find(location), Is.SameAs(credential));
                Assert.That(((AzureStorageProvider)provider).Status, Is.EqualTo("Empty"));
                Assert.That(handler.Calls, Is.EqualTo(2));
            }
            panel.Verify(item => item.GetSecret<ISecretPassword>(
                key: "https://acctdemo.blob.core.windows.net/",
                promptFormat: "AzureStorage_Prompt_Secret",
                promptArgs: It.IsAny<IEnumerable<string>>(),
                token: It.IsAny<CancellationToken>()),
                Times.Once);
        });
    }

    [TestCase("sv=test&sig=SYNTHETICSIG", AzureStorageSessionTest.ConnectionString, true)]
    [TestCase(AzureStorageSessionTest.ConnectionString, "sv=test&sig=SYNTHETICSIG", false)]
    public async Task Refresh_AfterDeniedAutoDetectsReplacementKind(
        string initial, string replacement, bool connectionString) {
        using var password = new SecureString();
        foreach (var character in replacement) {
            password.AppendChar(character);
        }
        var secret = new Mock<ISecretPassword>();
        secret.SetupGet(item => item.Password).Returns(password);
        var panel = new Mock<IPanel>();
        panel.Setup(item => item.GetSecret<ISecretPassword>(
            key: "https://acctdemo.blob.core.windows.net/",
            promptFormat: "AzureStorage_Prompt_Secret",
            promptArgs: It.IsAny<IEnumerable<string>>(),
            token: It.IsAny<CancellationToken>()))
            .ReturnsAsync(secret.Object);
        using var handler = new Handler([
            new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("") },
            Page([])
        ]);
        using var http = new HttpClient(handler);
        var factory = new AzureStorageProviderFactory(new AzureStorageReader(new HttpClientTransport(http)));
        var session = new AzureStorageSession();
        var location = new AzureStorageLocation(Blob: true, "acctdemo", null, "");
        Assert.That(session.Store(location, initial), Is.Not.Null);
        await ImportSandbox.Enter([factory, session], async () => {
            using var provider = await ((IProviderFactory)factory).CreateFor(
                id: location.Id,
                panel: panel.Object,
                cancellationToken: CancellationToken.None);
            await provider.Refresh(CancellationToken.None);
            Assert.That(session.Find(location), Is.Null);
            Assert.That(((AzureStorageProvider)provider).Status, Is.EqualTo("Access denied"));

            await provider.Refresh(CancellationToken.None);

            var credential = session.Find(location);
            Assert.That(credential, Is.Not.Null, ((AzureStorageProvider)provider).Status);
            using (Assert.EnterMultipleScope()) {
                Assert.That(credential.SharedKey?.AccountName, Is.EqualTo(connectionString ? location.Account : null));
                Assert.That(credential.Sas?.Signature, Is.EqualTo(connectionString ? null : replacement));
                Assert.That(((AzureStorageProvider)provider).Status, Is.EqualTo("Empty"));
                Assert.That(handler.Calls, Is.EqualTo(2));
            }
            panel.Verify(item => item.GetSecret<ISecretPassword>(
                key: "https://acctdemo.blob.core.windows.net/",
                promptFormat: "AzureStorage_Prompt_Secret",
                promptArgs: It.IsAny<IEnumerable<string>>(),
                token: It.IsAny<CancellationToken>()),
                Times.Once);
        });
    }

    [TestCase("https://acctdemo.blob.core.windows.net/logs/Dir/", true)]
    [TestCase("https://acctdemo.file.core.windows.net/share/Dir/", false)]
    public async Task CreateFor_RecognizesStorageHttpsUrl(string url, bool blob) {
        var factory = new AzureStorageProviderFactory();
        var session = new AzureStorageSession();
        await ImportSandbox.Enter([factory, session], async () => {
            var factories = new ProviderFactorySet([factory]);
            using var provider = await factories.CreateFor(url, new TestPanel(), CancellationToken.None);
            Assert.That(provider, Is.TypeOf<AzureStorageProvider>());
            var azure = (AzureStorageProvider)provider;
            using (Assert.EnterMultipleScope()) {
                Assert.That(azure.ID, Is.EqualTo(url));
                Assert.That(azure.Location.Blob, Is.EqualTo(blob));
                Assert.That(azure.Location.Account, Is.EqualTo("acctdemo"));
                Assert.That(azure.Location.Path, Is.EqualTo("Dir/"));
            }
        });
    }

    private sealed class Handler : HttpMessageHandler {
        private readonly Queue<HttpResponseMessage> Responses;
        internal int Calls { get; private set; }

        internal Handler(IEnumerable<HttpResponseMessage> responses) {
            Responses = new(responses);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
            Calls++;
            return Task.FromResult(Responses.Dequeue());
        }
    }
}
