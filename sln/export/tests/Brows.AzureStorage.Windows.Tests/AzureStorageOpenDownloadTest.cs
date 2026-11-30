using Brows.Composition;
using Brows.Exports;
using System;
using System.IO;
using System.Threading.Tasks;

namespace Brows;

[TestFixture]
internal sealed class AzureStorageOpenDownloadTest {
    [Test]
    public async Task Work_MarksFileBeforeOpening() {
        var path = Path.GetTempFileName();
        try {
            var opener = new Mock<IOpenFile>();
            opener.Setup(service => service.Work(path, CancellationToken.None)).Returns(() => {
                using (Assert.EnterMultipleScope()) {
                    Assert.That(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly), Is.True);
                    Assert.That(File.ReadAllText(path + ":Zone.Identifier"),
                        Is.EqualTo("[ZoneTransfer]\r\nZoneId=3\r\n"));
                }
                return Task.FromResult(true);
            });
            IAzureStorageOpenDownload download = new AzureStorageOpenDownload { OpenFile = opener.Object };
            Assert.That(await download.Work(path, CancellationToken.None), Is.True);
            opener.Verify(service => service.Work(path, CancellationToken.None), Times.Once);
        }
        finally {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
    }

    [Test]
    public async Task Work_FailedMarkSkipsOpener() {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "download.txt");
        var opener = new Mock<IOpenFile>(MockBehavior.Strict);
        IAzureStorageOpenDownload download = new AzureStorageOpenDownload { OpenFile = opener.Object };
        Assert.That(await download.Work(path, CancellationToken.None), Is.False);
        opener.VerifyNoOtherCalls();
    }
}
