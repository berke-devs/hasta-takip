using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using HastaTakip.Core;

namespace HastaTakip.Desktop.Views;

/// <summary>Sunucuya bağlanılırken görünen küçük pencere. Bağlanılamazsa nedenini yazar ve yeniden denemeye izin verir.</summary>
public sealed class StartWindow : Window
{
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _progress = new() { IsIndeterminate = true };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, IsVisible = false };
    private readonly Func<Action<string>, Task> _work;

    /// <param name="work">Bağlanma işi; bitince pencere kapanır.</param>
    public StartWindow(Func<Action<string>, Task> work)
    {
        _work = work;
        Title = "HastaTakip";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var retry = new Button { Content = "Yeniden dene", Classes = { "primary" } };
        retry.Click += async (_, _) => await Run();
        var close = new Button { Content = "Kapat", Classes = { "secondary" }, IsCancel = true };
        close.Click += (_, _) => Close();
        _buttons.Children.AddRange([close, retry]);
        Content = new StackPanel
        {
            Margin = new Thickness(28, 24), Spacing = 14,
            Children = { new TextBlock { Text = "HastaTakip", Classes = { "title" } }, _status, _progress, _buttons },
        };
        Opened += async (_, _) => await Run();
    }

    protected override Type StyleKeyOverride => typeof(Window);

    private async Task Run()
    {
        _buttons.IsVisible = false;
        _progress.IsVisible = true;
        _status.Text = "Sunucuya bağlanılıyor…";
        try
        {
            await _work(text => Dispatcher.UIThread.Post(() => _status.Text = text));
            Close();
        }
        catch (UserException e)
        {
            _status.Text = e.Message;
            _progress.IsVisible = false;
            _buttons.IsVisible = true;
        }
    }
}
