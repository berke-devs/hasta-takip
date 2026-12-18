using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace HastaTakip.Desktop.Views;

/// <summary>Sağdan sola geçen yazı (bayram ve resmî tatil kutlaması). Fare üstündeyken durur; yazı boşsa görünmez.</summary>
public sealed class PassingText : Panel
{
    public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<PassingText, string>(nameof(Text), "");
    private const double Speed = 70; // saniyede piksel

    private readonly TranslateTransform _shift = new();
    private readonly TextBlock _text;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private double _left;

    public PassingText()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent; // fare bütün şeritte algılansın
        IsVisible = false;
        _text = new TextBlock
        {
            RenderTransform = _shift, TextWrapping = TextWrapping.NoWrap, FontSize = 15.5, FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#FFD9A0")), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        Children.Add(_text);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Move());
        _timer.Stop();
    }

    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != TextProperty) return;
        _text.Text = Text;
        ToolTip.SetTip(this, Text);
        IsVisible = _timer.IsEnabled = Text.Length > 0;
        _left = double.NaN;
    }

    // Yazı şeritten uzun olabilir: kendi boyunda ölçülür, kesilmez.
    protected override Size MeasureOverride(Size available)
    {
        _text.Measure(Size.Infinity);
        return new Size(0, _text.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        _text.Arrange(new Rect(0, 0, _text.DesiredSize.Width, final.Height));
        return final;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    private void Move()
    {
        var passed = Math.Min(_clock.Elapsed.TotalSeconds, 0.1); // program aşağıdayken geçen süre sıçratmasın
        _clock.Restart();
        if (!IsEffectivelyVisible || Bounds.Width <= 0) return;
        if (double.IsNaN(_left)) _left = Bounds.Width; // sağdan girer
        else if (!IsPointerOver) _left -= Speed * passed;
        if (_left < -_text.DesiredSize.Width) _left = Bounds.Width;
        _shift.X = _left;
    }
}