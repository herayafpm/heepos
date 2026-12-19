using System.Windows;
using System.Windows.Controls;
using HeePOS.Infrastructure;

namespace HeePOS.Views;

/// <summary>
/// TextBox for forms built in code. Implicit styles do not apply to derived types, so the
/// themed TextBox style is assigned explicitly; <see cref="Hint"/> is the placeholder text.
/// </summary>
internal sealed class HintBox : TextBox
{
    public HintBox()
    {
        if (Application.Current?.TryFindResource(typeof(TextBox)) is Style style) Style = style;
    }

    public string Hint
    {
        get => Placeholder.GetText(this);
        set => Placeholder.SetText(this, value);
    }
}
