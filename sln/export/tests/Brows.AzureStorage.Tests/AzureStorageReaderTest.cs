using Azure.Core.Pipeline;
using Brows.Entries;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace Brows;

[TestFixture]
internal sealed class AzureStorageReaderTest {
    private static readonly AzureStorageCredential Credential = new("sv=test&sig=SYNTHETICSIG%2B%3D");

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    public async Task ConnectionString_SignsListingAndDownload(bool blob, bool accountRoot) {
        var location = new AzureStorageLocation(blob, "acctdemo", "logs", "");
        var credential = AzureStorageCredential.FromConnectionString(
            location, AzureStorageSessionTest.ConnectionString);
        Assert.That(credential, Is.Not.Null);
        var requests = 0;
        var listingXml = accountRoot
            ? blob ? "<Containers/>" : "<Shares/>"
            : blob ? "<Blobs/>" : "<Entries/>";
        using var handler = new Handler(request => {
            requests++;
            Assert.That(request.Headers.Authorization?.Scheme, Is.EqualTo("SharedKey"));
            Assert.That(request.Headers.Authorization.Parameter, Does.StartWith("acctdemo:"));
            Assert.That(request.RequestUri.Query, Does.Not.Contain("sig="));
            return new HttpResponseMessage(HttpStatusCode.OK) {
                Content = requests == 1
                    ? new StringContent(
                        content: "<EnumerationResults>" + listingXml + "</EnumerationResults>",
                        encoding: Encoding.UTF8,
                        mediaType: "application/xml")
                    : new ByteArrayContent([1, 2, 3])
            };
        });
        using var http = new HttpClient(handler);
        var reader = new AzureStorageReader(new HttpClientTransport(http));
        var listingLocation = accountRoot ? location with { Resource = null } : location;
        var page = await reader.List(listingLocation, credential, null, 2, CancellationToken.None);
        Assert.That(page.Items, Is.Empty);
        var item = new AzureStorageItem("id", "file", AzureStorageKind.File, "a/../file");
        using var read = await reader.Read(location, credential, item, null, CancellationToken.None);
        using var copy = new MemoryStream();
        await read.CopyToAsync(copy);
        using (Assert.EnterMultipleScope()) {
            Assert.That(copy.ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(handler.Requests.Last().Uri, Does.Contain("a/%2E%2E/file"));
            Assert.That(requests, Is.EqualTo(2));
        }
    }

    [TestCase("dir/", "dir/")]
    [TestCase("a//b", "a//b")]
    [TestCase("a/../b", "a/%2E%2E/b")]
    [TestCase(@"a\b", "a%5Cb")]
    [TestCase("a%b", "a%25b")]
    [TestCase("+plus", "%2Bplus")]
    [TestCase("\u2603", "%E2%98%83")]
    public async Task Read_BlobPreservesExactNameAndRequestsRange(string name, string expected) {
        using var handler = new Handler(request => new HttpResponseMessage(HttpStatusCode.PartialContent) {
            Content = new ByteArrayContent([0, 255]) { Headers = { ContentLength = 2 } }
        });
        using var client = new HttpClient(handler);
        var reader = new AzureStorageReader(new HttpClientTransport(client));
        var location = new AzureStorageLocation(Blob: true, "acctdemo", "logs", "");
        var read = await reader.Read(
            location: location,
            credential: Credential,
            item: new("", "", AzureStorageKind.Blob, name),
            limit: 2,
            token: CancellationToken.None);
        await using var stream = read.Content;
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        var request = handler.Requests.Single();
        using (Assert.EnterMultipleScope()) {
            Assert.That(request.Uri.Split('?')[0],
                Is.EqualTo("https://acctdemo.blob.core.windows.net/logs/" + expected));
            Assert.That(request.Range, Is.EqualTo("bytes=0-1"));
            Assert.That(copy.ToArray(), Is.EqualTo(new byte[] { 0, 255 }));
            Assert.That(read.Length, Is.EqualTo(2));
        }
    }

    [Test]
    public async Task List_FilesRetriesWithoutTimestampsAndRemembersFallback() {
        var count = 0;
        using var handler = new Handler(request => {
            count++;
            return count == 1 ? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("") } :
                new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent("<EnumerationResults><Entries><File><Name>big</Name><Properties>" +
                        "<Content-Length>4294967298</Content-Length></Properties></File></Entries>" +
                        "<NextMarker>next</NextMarker></EnumerationResults>", Encoding.UTF8, "application/xml")
                };
        });
        using var client = new HttpClient(handler);
        var reader = new AzureStorageReader(new HttpClientTransport(client));
        var location = new AzureStorageLocation(Blob: false, "acctdemo", "logs", "dir./");
        var page = await reader.List(location, Credential, null, 2, CancellationToken.None);
        await reader.List(location, Credential, page.Marker, 2, CancellationToken.None);
        Assert.That(handler.Requests, Has.Count.EqualTo(3));
        using (Assert.EnterMultipleScope()) {
            Assert.That(handler.Requests[0].Uri, Does.Contain("include=Timestamps").IgnoreCase);
            Assert.That(handler.Requests[1].Uri, Does.Not.Contain("include="));
            Assert.That(handler.Requests[2].Uri, Does.Not.Contain("include="));
            Assert.That(handler.Requests[2].Uri, Does.Contain("marker=next"));
            Assert.That(handler.Requests[0].AllowDot, Is.EqualTo("true"));
            Assert.That(page.Items.Single().Length, Is.EqualTo(4294967298L));
            Assert.That(page.Items.Single().Key, Is.EqualTo("dir./big"));
        }
    }

    [Test]
    public async Task List_BlobKeepsObjectDistinctFromLikeNamedPrefix() {
        const string xml = "<EnumerationResults><Blobs><BlobPrefix><Name>reports/</Name></BlobPrefix>" +
            "<Blob><Name>reports</Name><Properties><Content-Length>0</Content-Length><AccessTier>Archive</AccessTier>" +
            "</Properties></Blob></Blobs><NextMarker>continue</NextMarker></EnumerationResults>";
        using var handler = new Handler(request => new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent(xml, Encoding.UTF8, "application/xml")
        });
        using var client = new HttpClient(handler);
        var reader = new AzureStorageReader(new HttpClientTransport(client));
        var location = new AzureStorageLocation(Blob: true, "acctdemo", "logs", "");
        var page = await reader.List(location, Credential, "a+b", 3, CancellationToken.None);
        using (Assert.EnterMultipleScope()) {
            Assert.That(page.Marker, Is.EqualTo("continue"));
            Assert.That(handler.Requests.Single().Uri, Does.Contain("marker=a%2Bb").IgnoreCase);
            Assert.That(page.Items.Select(i => i.ID), Is.EquivalentTo(new[] {
                "https://acctdemo.blob.core.windows.net/logs/reports/", "azblob-item://acctdemo/logs/reports"
            }));
            Assert.That(page.Items.Single(i => i.Key is not null).Archived, Is.True);
        }
    }

    [TestCase(HttpStatusCode.Forbidden, "Denied", 1)]
    [TestCase(HttpStatusCode.ServiceUnavailable, "Throttled", 4)]
    [TestCase(HttpStatusCode.Redirect, "Transport", 1)]
    public async Task List_ReportsSanitizedFailures(HttpStatusCode status, string kind, int expectedRequests) {
        using var handler = new Handler(request => {
            var response = new HttpResponseMessage(status) {
                Content = new StringContent("AuthenticationErrorDetail: SYNTHETICSIG")
            };
            response.Headers.Add("x-ms-request-id", "request-123");
            response.Headers.Add("x-ms-error-code", "StorageError");
            response.Headers.Add("x-ms-retry-after-ms", "1");
            if (status == HttpStatusCode.Redirect) {
                response.Headers.Location = new Uri("https://example.invalid/");
            }
            return response;
        });
        using var client = new HttpClient(handler);
        var reader = new AzureStorageReader(new HttpClientTransport(client));
        var location = new AzureStorageLocation(Blob: true, "acctdemo", null, "");
        var error = await Assert.ThrowsAsync<AzureStorageException>(async () =>
            await reader.List(location, Credential, null, 2, CancellationToken.None));
        using (Assert.EnterMultipleScope()) {
            Assert.That(error.Kind, Is.EqualTo(kind));
            Assert.That(error.Status, Is.EqualTo((int)status));
            Assert.That(error.ErrorCode, Is.EqualTo("StorageError"));
            Assert.That(error.RequestId, Is.EqualTo("request-123"));
            Assert.That(error.InnerException, Is.Null);
            Assert.That(error.ToString(), Does.Not.Contain("SYNTHETICSIG"));
            Assert.That(error.ToString(), Does.Not.Contain("AuthenticationErrorDetail"));
            Assert.That(handler.Requests, Has.Count.EqualTo(expectedRequests));
        }
    }

    [TestCase(0)]
    [TestCase(3)]
    public async Task Preview_IgnoresStaleSizeAndCapsFullResponse(int maximum) {
        using var handler = new Handler(request => new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new ByteArrayContent([1, 2, 3, 4, 5])
        });
        using var http = new HttpClient(handler);
        var factory = new AzureStorageProviderFactory(new AzureStorageReader(new HttpClientTransport(http))) {
            Session = new AzureStorageSession()
        };
        var location = new AzureStorageLocation(Blob: false, "acctdemo", "share", "");
        factory.Session.Store(location, "sv=test&sig=SYNTHETICSIG");
        using var provider = new AzureStorageProvider(factory, location);
        var entry = new AzureStorageEntry(provider, new("id", "file", AzureStorageKind.File, "file", 0));
        IEntryStreamSource source = new AzureStoragePreviewStreamSource(entry, maximum);
        using var ready = await source.StreamReady(CancellationToken.None);
        await using var stream = source.Stream;
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        using (Assert.EnterMultipleScope()) {
            Assert.That(copy.ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }[..maximum]));
            Assert.That(handler.Requests, Has.Count.EqualTo(1));
            Assert.That(source.StreamLength, Is.Zero);
        }
    }

    private sealed class Handler : HttpMessageHandler {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> Respond;
        internal List<(string Uri, string Range, string AllowDot)> Requests { get; } = [];

        internal Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) {
            Respond = respond;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) {
            var headers = request.Headers;
            var range = headers.TryGetValues("x-ms-range", out var ranges)
                ? ranges.Single()
                : headers.Range?.ToString();
            var dots = headers.TryGetValues("x-ms-allow-trailing-dot", out var values) ? values.Single() : null;
            Requests.Add((request.RequestUri.OriginalString, range, dots));
            return Task.FromResult(Respond(request));
        }
    }
}
