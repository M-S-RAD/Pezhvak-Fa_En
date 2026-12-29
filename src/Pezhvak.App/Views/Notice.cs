using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Shapes;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using FlowDirection = System.Windows.FlowDirection;

namespace Pezhvak.App.Views;

// Same animation in the app and in the non-activating desktop overlay.
internal sealed class NoticeCard : Border
{
    private readonly DispatcherTimer _hold = new();
    private readonly TranslateTransform _rise = new();
    private readonly ScaleTransform _ring = new();
    private readonly Ellipse _halo = new();
    private Action? _done;
    private readonly bool _important;
    private static TimeSpan Ms(double n) => TimeSpan.FromMilliseconds(n);

    public NoticeCard(string message, bool important)
    {
        _important = important;
        FlowDirection = FlowDirection.RightToLeft;
        IsHitTestVisible = false;
        MaxWidth = 410;
        CornerRadius = new CornerRadius(17);
        Padding = new Thickness(14, 11, 14, 11);
        Margin = new Thickness(10);
        BorderThickness = new Thickness(1);
        RenderTransform = _rise;
        string tone = important ? "DangerBrush" : "PrimaryBrush";
        SetResourceReference(BackgroundProperty, "CardBrush");
        SetResourceReference(BorderBrushProperty, tone);
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = .2 };
        var panel = new DockPanel();
        var badge = new Grid { Width = 38, Height = 38, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,10,0) };
        _halo.SetResourceReference(Shape.StrokeProperty, tone);
        _halo.Opacity = 0;
        _halo.StrokeThickness = 2;
        _halo.RenderTransform = _ring;
        _halo.RenderTransformOrigin = new System.Windows.Point(.5,.5);
        badge.Children.Add(_halo);
        var dot = new Border { Width=30, Height=30, CornerRadius=new CornerRadius(15) };
        dot.SetResourceReference(BackgroundProperty, important ? "DangerLightBrush" : "PrimaryLightBrush");
        var symbol = new TextBlock { FontFamily = new FontFamily("Segoe UI Symbol"), Text = important ? "!" : "✓", FontSize=18,
            FontWeight=FontWeights.Bold, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
        symbol.SetResourceReference(TextBlock.ForegroundProperty, tone);
        dot.Child = symbol;
        badge.Children.Add(dot);
        panel.Children.Add(badge);
        var text = new TextBlock { Text=message, FontFamily=new FontFamily("Tahoma"), FontSize=14,
            TextWrapping=TextWrapping.Wrap, LineHeight=23, VerticalAlignment=VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        panel.Children.Add(text);
        Child = panel;
        _hold.Tick += (_,_) => Fade();
        Unloaded += (_,_) => Stop();
    }

    public void Play(Action done)
    {
        _done = done;
        if (SystemParameters.ClientAreaAnimation)
        {
            _rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Math.Max(155,ActualHeight + 35), 0, Ms(360))
                { EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut } });
            var pulse = new DoubleAnimation(.76, 1.36, Ms(520)) { RepeatBehavior=new RepeatBehavior(_important ? 2 : 1), BeginTime=Ms(190) };
            _ring.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            _ring.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
            _halo.BeginAnimation(OpacityProperty, new DoubleAnimation(_important ? .94 : .52, 0, Ms(520))
                { RepeatBehavior=pulse.RepeatBehavior, BeginTime=Ms(190) });
        }
        _hold.Interval = Ms(_important ? 4100 : 2600);
        _hold.Start();
    }

    private void Fade()
    {
        _hold.Stop();
        if (!SystemParameters.ClientAreaAnimation) { _done?.Invoke(); return; }
        var fade = new DoubleAnimation(1,0,Ms(240));
        fade.Completed += (_,_) => _done?.Invoke();
        BeginAnimation(OpacityProperty,fade);
    }

    public void Stop()
    {
        _hold.Stop();
        _done = null;
    }
}

internal sealed class Notice : Window
{
    private static Notice? _current;
    public static void ShowMessage(string message) => ShowMessage(message, true);
    public static void ShowMessage(string message, bool important)
    {
        _current?.Close();
        _current = new Notice(message, important);
        _current.Show();
    }

    private Notice(string message, bool important)
    {
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        SizeToContent = SizeToContent.Height;
        Width = 402;
        IsHitTestVisible = false;
        var card = new NoticeCard(message,important);
        Content = card;
        Opacity = 0;
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - Width - 12;
            Top = area.Bottom - ActualHeight - 12;
            card.Play(Close);
            Opacity = 1;
        };
        Closed += (_, _) => { card.Stop(); if (_current == this) _current=null; };
    }
}