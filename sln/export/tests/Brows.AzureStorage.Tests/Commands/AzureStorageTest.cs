using Brows.Panels;
using System;
using System.Reflection;

namespace Brows.Commands;

[TestFixture]
internal sealed class AzureStorageTest {
    private static ICommand CreateCommand() {
        var command = new AzureStorage();
        var framework = typeof(ICommand).Assembly;
        var cliProviderType = framework.GetType("Brows.Commands.CommandCliProvider", throwOnError: true);
        var cliProvider = Activator.CreateInstance(cliProviderType, nonPublic: true);
        typeof(Command).GetProperty("CommandCliProvider", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(command, cliProvider);
        return command;
    }

    [TestCase("acctdemo", "https://acctdemo.blob.core.windows.net/")]
    [TestCase("account=acctdemo kind=blob", "https://acctdemo.blob.core.windows.net/")]
    [TestCase("account=ACCTDEMO kind=file", "https://acctdemo.file.core.windows.net/")]
    public void TriggeredWork_OpensStorageAccount(string parameter, string expected) {
        using var cancellation = new CancellationTokenSource();
        var panel = new Mock<IPanel>(MockBehavior.Strict);
        panel.Setup(item => item.Provide(expected, cancellation.Token)).ReturnsAsync(true);
        var context = new TestCommandContext {
            Token = cancellation.Token,
            Panels = { Panels = { panel.Object } },
            Line = new TestCommandLine { Command = "AzureStorage", Input = "azure-storage", Parameter = parameter }
        };

        Assert.That(CreateCommand().TriggeredWork(context), Is.True);
        panel.Verify(item => item.Provide(expected, cancellation.Token), Times.Once);
        panel.VerifyNoOtherCalls();
    }

    [Test]
    public void TriggeredWork_WherePanelOpensNewPanel() {
        const string url = "https://acctdemo.file.core.windows.net/";
        using var cancellation = new CancellationTokenSource();
        var panel = new Mock<IPanel>(MockBehavior.Strict);
        var commander = new Mock<ICommander>(MockBehavior.Strict);
        commander.Setup(item => item.AddPanel(url, cancellation.Token)).ReturnsAsync(true);
        var context = new TestCommandContext {
            Token = cancellation.Token,
            Commander = commander.Object,
            Panels = { Panels = { panel.Object } },
            Line = new TestCommandLine {
                Command = "AzureStorage",
                Input = "azure-storage",
                Parameter = "acctdemo kind=file where=panel"
            }
        };

        Assert.That(CreateCommand().TriggeredWork(context), Is.True);
        commander.Verify(item => item.AddPanel(url, cancellation.Token), Times.Once);
        commander.VerifyNoOtherCalls();
        panel.VerifyNoOtherCalls();
    }

    [TestCase("account=ab")]
    [TestCase("account=bad/account")]
    [TestCase("account=acctdemo kind=42")]
    public void TriggeredWork_InvalidParameterDoesNotNavigate(string parameter) {
        var panel = new Mock<IPanel>(MockBehavior.Strict);
        var context = new TestCommandContext {
            Panels = { Panels = { panel.Object } },
            Line = new TestCommandLine { Command = "AzureStorage", Input = "azure-storage", Parameter = parameter }
        };

        Assert.That(CreateCommand().TriggeredWork(context), Is.False);
        panel.VerifyNoOtherCalls();
    }
}
