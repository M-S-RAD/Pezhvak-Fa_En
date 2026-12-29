using System.Windows;
using System.Windows.Media.Animation;
using Pezhvak.Core.Models;
using Button = System.Windows.Controls.Button;

namespace Pezhvak.App.Views;

public partial class LayoutPicker : Window
{
    public uint Target { get; private set; }

    public LayoutPicker(IReadOnlyList<KeyboardLayoutInfo> layouts)
    {
        InitializeComponent();
        foreach (var layout in layouts)
        {
            string label = layouts.Count(x => x.DisplayName == layout.DisplayName) > 1
                ? layout.ToString() : layout.DisplayName;
            var button = new Button { Content = label, Margin = new Thickness(0, 3, 0, 3),
                ToolTip = layout.HklText, Style = (Style)FindResource("PrimaryButton") };
            button.Click += (_, _) => { Target = layout.Hkl; DialogResult = true; };
            Choices.Children.Add(button);
        }
        Loaded += (_, _) =>
        {
            Choices.Children[0].Focus();
            if (SystemParameters.ClientAreaAnimation && Content is FrameworkElement surface)
            {
                var lift = new System.Windows.Media.TranslateTransform();
                surface.RenderTransform = lift;
                lift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                    new DoubleAnimation(ActualHeight, 0, TimeSpan.FromMilliseconds(255))
                    { EasingFunction = new CubicEase { EasingMode=EasingMode.EaseOut } });
            }
        };
        Deactivated += (_, _) => { if (IsVisible && Target == 0) Close(); };
    }
}