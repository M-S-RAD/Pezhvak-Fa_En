using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Application = System.Windows.Application;
using Pezhvak.App;
using Pezhvak.Core.Models;
using Pezhvak.Core.Services;
using Brush = System.Windows.Media.Brush;
using ComboBox = System.Windows.Controls.ComboBox;
using UserControl = System.Windows.Controls.UserControl;

namespace Pezhvak.App.Views;

public partial class LayoutsPage : UserControl
{
    private readonly IAppHost _host;
    private bool _rebuilding;

    public LayoutsPage(IAppHost host)
    {
        _host = host;
        InitializeComponent();
        Rebuild();
    }

    public void Rebuild()
    {
        if (_rebuilding)
            return;

        _rebuilding = true;
        Rows.Children.Clear();

        var layouts = LayoutCatalog.DiscoverAll();
        var profiles = _host.Settings.LanguageProfiles;
        if (layouts.Count == 0)
        {
            Rows.Children.Add(new TextBlock
            {
                Text = "هیچ چیدمان صفحه‌کلیدی پیدا نشد.",
                Style = (Style)Application.Current.Resources["MutedText"]
            });
            _rebuilding = false;
            return;
        }

        if (profiles.Count == 0)
        {
            Rows.Children.Add(new TextBlock
            {
                Text = "هیچ پروفایل زبانی ساخته نشد. از «بازنشانی» استفاده کنید.",
                Style = (Style)Application.Current.Resources["MutedText"]
            });
            _rebuilding = false;
            return;
        }

        var choices = new List<string> { "بدون صدا" };
        choices.AddRange(profiles.Select(p => p.DisplayName));

        foreach (var info in layouts)
        {
            var card = new Border
            {
                Style = (Style)Application.Current.Resources["CardBorder"],
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(14)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel();
            text.Children.Add(new TextBlock
            {
                Text = info.DisplayName,
                Foreground = (Brush)Application.Current.Resources["TextBrush"],
                FontSize = 14
            });
            text.Children.Add(new TextBlock
            {
                Text = info.HklText,
                Foreground = (Brush)Application.Current.Resources["MutedBrush"],
                FontSize = 11
            });

            var combo = new ComboBox
            {
                Width = 230,
                ItemsSource = choices
            };

            var current = profiles.FirstOrDefault(p => p.Layouts.Contains(info.Hkl));
            combo.SelectedIndex = current is null ? 0 : profiles.IndexOf(current) + 1;

            combo.SelectionChanged += (_, _) =>
            {
                if (_rebuilding || combo.SelectedIndex < 0)
                    return;

                LanguageProfile? profile = combo.SelectedIndex == 0
                    ? null
                    : profiles[combo.SelectedIndex - 1];
                ApplyAssignment(info, profile);
            };

            Grid.SetColumn(text, 0);
            Grid.SetColumn(combo, 1);
            grid.Children.Add(text);
            grid.Children.Add(combo);
            card.Child = grid;
            Rows.Children.Add(card);
        }

        _rebuilding = false;
        UpdateStatus($"چیدمان‌های شناسایی‌شده: {layouts.Count} · پروفایل‌ها: {profiles.Count}");
    }

    private void ApplyAssignment(KeyboardLayoutInfo info, LanguageProfile? profile)
    {
        var settings = _host.Settings;

        foreach (var p in settings.LanguageProfiles)
            p.Layouts.Remove(info.Hkl);

        if (profile is not null)
            profile.Layouts.Add(info.Hkl);

        settings.Normalize();
        _host.SaveSettings();
        _host.RefreshHome();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        Rebuild();
        _host.ShowToast("فهرست چیدمان‌ها به‌روز شد.");
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        LanguageProfileCatalog.ResetLayouts(_host.Settings);
        _host.SaveSettings();
        Rebuild();
        _host.RefreshHome();
        _host.ShowToast("چیدمان‌ها به پیش‌فرض بازگردانی شد (صداهای شخصی حفظ می‌شوند).");
    }

    private void UpdateStatus(string message)
    {
        StatusText.Text = message;
        StatusText.Foreground = (Brush)Application.Current.Resources["MutedBrush"];
    }
}
