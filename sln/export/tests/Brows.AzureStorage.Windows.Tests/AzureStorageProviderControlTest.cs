using Brows.Entries;
using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace Brows;

[TestFixture]
[Apartment(ApartmentState.STA)]
internal sealed class AzureStorageProviderControlTest {
    [Test]
    public void Resource_ProviderIconContainsSvgPaths() {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var dictionary = new ResourceDictionary {
            Source = new Uri("/Brows.AzureStorage.Windows;component/Resource/Resource.xaml", UriKind.Relative)
        };
        var template = (DataTemplate)dictionary["Brows.Style.AzureStorageProvider.Icon"];
        var viewbox = (Viewbox)template.LoadContent();
        var canvas = (Canvas)viewbox.Child;
        Assert.That(canvas.Children.Count, Is.EqualTo(5));
        foreach (Path path in canvas.Children) {
            Assert.That(path.Data.Bounds.IsEmpty, Is.False);
        }
        using (Assert.EnterMultipleScope()) {
            Assert.That(canvas.Width, Is.EqualTo(18));
            Assert.That(canvas.Height, Is.EqualTo(18));
        }
    }

    [Test]
    public void Resource_NameTemplateBindsEntryIcon() {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var dictionary = new ResourceDictionary {
            Source = new Uri("/Brows.AzureStorage.Windows;component/Resource/Resource.xaml", UriKind.Relative)
        };
        var template = (DataTemplate)dictionary["AzureStorageEntry_Name"];
        var row = (EntryNameGrid)template.LoadContent();
        using (Assert.EnterMultipleScope()) {
            Assert.That(row.GetBindingExpression(EntryNameGrid.IconProperty)?.ParentBinding.Path.Path,
                Is.EqualTo("Item[Icon]"));
            Assert.That(row.GetBindingExpression(EntryNameGrid.TextProperty)?.ParentBinding.Path.Path,
                Is.EqualTo("Item[Name]"));
        }
    }

    [Test]
    public void Resource_ResolvesPanelControlAndItsTemplate() {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary {
            Source = new Uri("/Brows.Framework.Windows;component/Resource/Resource.xaml", UriKind.Relative)
        });
        var dictionary = new ResourceDictionary {
            Source = new Uri("/Brows.AzureStorage.Windows;component/Resource/Resource.xaml", UriKind.Relative)
        };
        var template = (DataTemplate)dictionary["PanelProvider_AzureStorageProvider"];
        var control = (AzureStorageProviderControl)template.LoadContent();
        control.Resources.MergedDictionaries.Add(dictionary);
        Assert.That(control.ApplyTemplate(), Is.True);
        Assert.That(control.Template, Is.Not.Null);
    }
}
