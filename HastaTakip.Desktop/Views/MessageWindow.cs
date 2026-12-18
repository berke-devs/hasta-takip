using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace HastaTakip.Desktop.Views;

/// <summary>Kısa haber ya da onay penceresi.</summary>
public sealed class MessageWindow : Window
{
    private MessageWindow(string title, string text, string? action)
    {
        Title = "HastaTakip";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = action is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;

        var close = new Button { Content = action is null ? "Tamam" : "Vazgeç", Classes = { action is null ? "primary" : "secondary" }, IsCancel = true };
        close.Click += (_, _) => Close(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Children = { close } };
        if (action is not null)
        {
            var go = new Button { Content = action, Classes = { "danger" } };
            go.Click += (_, _) => Close(true);
            buttons.Children.Add(go);
        }
        Content = new StackPanel
        {
            Margin = new Thickness(28, 22), Spacing = 12,
            Children =
            {
                new TextBlock { Text = title, Classes = { "section" }, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) },
                buttons,
            },
        };
    }

    public MessageWindow(string title, string text) : this(title, text, null) { }

    protected override Type StyleKeyOverride => typeof(Window);

    public static async Task<bool> Ask(Window owner, string title, string text, string action) =>
        await new MessageWindow(title, text, action) { ShowInTaskbar = false }.ShowDialog<bool?>(owner) == true;
}
