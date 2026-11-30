using Brows.Operations;
using Brows.Panels;
using Brows.Providers;
using System;
using System.Reflection;

namespace Brows.Commands;

[TestFixture]
internal sealed class ViewTest {
    private AzureStorageProvider Provider;

    private static void SetCommandCliProvider(object command) {
        var framework = typeof(ICommand).Assembly;
        var cliProviderType = framework.GetType("Brows.Commands.CommandCliProvider", throwOnError: true);
        var cliProvider = Activator.CreateInstance(cliProviderType, nonPublic: true);
        var baseCommandType = framework.GetType("Brows.Commands.Command", throwOnError: true);
        var property = baseCommandType.GetProperty(
            "CommandCliProvider",
            BindingFlags.Instance | BindingFlags.NonPublic);
        property.SetValue(command, cliProvider);
    }

    private bool HasPreview() {
        return Provider.Detail.Active is not null;
    }

    private bool Work(string parameter, string input) {
        var command = new View();
        SetCommandCliProvider(command);
        var context = new TestCommandContext {
            Panels = { Panels = { new TestPanel { Column = 0, Provider = Provider } } },
            Line = new TestCommandLine {
                Input = input,
                Command = "AzureStorage_View",
                Trigger = input == "alt+p" ? "ALT+P" : null,
                Parameter = parameter
            }
        };
        return ((ICommand)command).TriggeredWork(context);
    }

    [SetUp]
    public void SetUp() {
        Provider = new(new AzureStorageProviderFactory(), new AzureStorageLocation(Blob: true, "acctdemo", "logs", ""));
    }

    [TearDown]
    public void TearDown() {
        Provider.Dispose();
    }

    [Test]
    public void View_TriggeredWork_TogglesPreviewWithoutPaletteParameters() {
        Assert.That(Work(parameter: null, input: "view"), Is.True);
        Assert.That(HasPreview(), Is.True);
        Assert.That(Work(parameter: null, input: "view"), Is.True);
        Assert.That(HasPreview(), Is.False);
    }

    [Test]
    public void View_TriggeredWork_TogglesPreviewWithAltPConfiguredParameter() {
        Assert.That(Work(parameter: "toggle=preview", input: "alt+p"), Is.True);
        Assert.That(HasPreview(), Is.True);
        Assert.That(Work(parameter: "toggle=preview", input: "alt+p"), Is.True);
        Assert.That(HasPreview(), Is.False);
    }
}
