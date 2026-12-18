using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace HastaTakip.Desktop.Views;

/// <summary>Ekranın sağ altında duran bildirim. Yazmayı bölmesin diye odağı almaz; kimse bakmadan kaybolmasın diye kapatılana kadar durur.</summary>
public sealed class NoticeWindow : Window
{
    public NoticeWindow(string title, IEnumerable<string> lines, string warning, Action? open, string openText = "Programı aç")
    {
        Title = "HastaTakip";
        Width = 400;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        Topmost = true;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var text = new StackPanel { Spacing = 6, Children = { new TextBlock { Text = title, Classes = { "section" }, TextWrapping = TextWrapping.Wrap } } };
        foreach (var line in lines) text.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap });
        if (warning.Length > 0) text.Children.Add(new TextBlock { Text = warning, Classes = { "error" }, TextWrapping = TextWrapping.Wrap });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var close = new Button { Content = "Kapat", Classes = { "secondary" } };
        close.Click += (_, _) => Close();
        buttons.Children.Add(close);
        if (open is not null)
        {
            var go = new Button { Content = openText, Classes = { "primary" } };
            go.Click += (_, _) => { open(); Close(); };
            buttons.Children.Add(go);
        }
        text.Children.Add(buttons);

        Content = new Border
        {
            BorderBrush = (IBrush)Application.Current!.FindResource("Plum")!, BorderThickness = new Thickness(1),
            Child = new DockPanel
            {
                Children =
                {
                    new Border { [DockPanel.DockProperty] = Dock.Left, Width = 8, Background = (IBrush)Application.Current!.FindResource("Plum")! },
                    new Border { Padding = new Thickness(20, 16), Child = text },
                },
            },
        };
        Opened += (_, _) => MoveToCorner();
        SizeChanged += (_, _) => MoveToCorner();
    }

    protected override Type StyleKeyOverride => typeof(Window);

    private void MoveToCorner()
    {
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen) return;
        var size = PixelSize.FromSize(Bounds.Size, screen.Scaling);
        var gap = (int)(16 * screen.Scaling);
        Position = new PixelPoint(screen.WorkingArea.Right - size.Width - gap, screen.WorkingArea.Bottom - size.Height - gap);
    }
}
