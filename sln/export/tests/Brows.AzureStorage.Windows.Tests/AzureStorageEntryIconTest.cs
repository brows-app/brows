using Brows.Exports;
using Brows.Win32;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Brows;

[TestFixture]
internal sealed class AzureStorageEntryIconTest {
    [TestCase(true, ".txt")]
    [TestCase(false, ".txt")]
    [TestCase(false, "")]
    [TestCase(false, null)]
    [TestCase(true, "")]
    public async Task Work_UsesFolderExtensionOrGenericFileIcon(bool directory, string extension) {
        using var cancellation = new CancellationTokenSource();
        var services = new Mock<IWin32WindowsServices>(MockBehavior.Strict);
        var icon = new BitmapImage();
        if (directory) {
            services.Setup(service => service.GetIconSource(Win32StockIcon.Folder, cancellation.Token))
                .ReturnsAsync(icon);
        }
        else if (string.IsNullOrEmpty(extension)) {
            services.Setup(service => service.GetIconSource(Win32StockIcon.DocNoAssoc, cancellation.Token))
                .ReturnsAsync(icon);
        }
        else {
            services.Setup(service => service.GetIconSource(extension, FileAttributes.None, cancellation.Token))
                .ReturnsAsync(icon);
        }
        IAzureStorageEntryIcon subject = new AzureStorageEntryIcon { Services = services.Object };
        object result = null;

        Assert.That(await subject.Work(directory, extension, value => result = value, cancellation.Token), Is.True);
        Assert.That(result, Is.SameAs(icon));
        services.VerifyAll();
        services.VerifyNoOtherCalls();
    }
}
