using System.Windows.Markup;
using VatisSync.Core;

namespace VatisSync;

/// <summary>
/// A text from Messages.resx, for XAML: <c>Text="{t:Text settings.syncing}"</c>. All the text the app shows lives in that
/// one file; a test fails if a label is written straight into the XAML.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension : MarkupExtension
{
    public TextExtension() { }

    public TextExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Messages.Get(new MessageKey(Key));
}
