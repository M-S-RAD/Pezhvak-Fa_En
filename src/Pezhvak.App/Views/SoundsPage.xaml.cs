using System.Windows;
using System.Windows.Controls;
using Pezhvak.Core.Models;
using UserControl = System.Windows.Controls.UserControl;

namespace Pezhvak.App.Views;

public partial class SoundsPage : UserControl
{
    private readonly IAppHost _host;
    private bool _syncingVolume;

    public SoundsPage(IAppHost host)
    {
        _host = host;
        InitializeComponent();

        VolumeSlider.Value = _host.Settings.AudioVolumePercent;
        VolumeValueText.Text = $"{_host.Settings.AudioVolumePercent}%";
        VolumeSlider.ValueChanged += OnVolumeChanged;
        Loaded += (_, _) => SyncVolume();

        RebuildCards();
    }

    public void Refresh()
    {
        RebuildCards();
        SyncVolume();
    }

    private void RebuildCards()
    {
        Cards.Children.Clear();
        Cards.Children.Add(new SoundEditor(_host, _host.Settings.CorrectionSound));
        foreach (var profile in _host.Settings.LanguageProfiles)
            Cards.Children.Add(new SoundEditor(_host, profile));
    }

    private void SyncVolume()
    {
        _syncingVolume = true;
        VolumeSlider.Value = _host.Settings.AudioVolumePercent;
        VolumeValueText.Text = $"{_host.Settings.AudioVolumePercent}%";
        _syncingVolume = false;
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingVolume)
            return;

        int percent = (int)Math.Round(e.NewValue);
        _host.Settings.AudioVolumePercent = percent;
        _host.Audio.SetVolume(percent);
        _host.SaveSettings();
        VolumeValueText.Text = $"{percent}%";
    }
}
