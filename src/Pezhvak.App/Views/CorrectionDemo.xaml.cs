using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Media;
using UserControl = System.Windows.Controls.UserControl;

namespace Pezhvak.App.Views;

// Illustrative text only. No input, editor access, keyboard hook or audio playback.
public partial class CorrectionDemo : UserControl
{
    private Window? _owner;
    private Storyboard? _loop;
    private bool _paused = !SystemParameters.ClientAreaAnimation;
    public CorrectionDemo()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _owner = Window.GetWindow(this);
            if (_owner != null) _owner.StateChanged += OwnerChanged;
            UpdatePlayback();
        };
        Unloaded += (_, _) =>
        {
            if (_owner != null) _owner.StateChanged -= OwnerChanged;
            _owner = null;
            UpdatePlayback();
        };
        IsVisibleChanged += (_, _) => UpdatePlayback();
    }

    public void SetShortcut(string? shortcut) => Chord.Text = shortcut ?? "میان‌بر در دسترس نیست";
    private void OwnerChanged(object? sender, EventArgs e) => UpdatePlayback();
    private void Toggle(object sender, RoutedEventArgs e)
    {
        _paused = !_paused;
        UpdatePlayback();
    }

    private void UpdatePlayback()
    {
        if (_owner is null || !IsVisible || _owner.WindowState == WindowState.Minimized)
        {
            _loop?.Remove(this);
            _loop = null;
            return;
        }
        Pause.Content = _paused ? "\uE768" : "\uE769";
        Pause.ToolTip = _paused ? "پخش نمایش" : "مکث نمایش";
        System.Windows.Automation.AutomationProperties.SetName(Pause, (string)Pause.ToolTip);
        if (_paused) { _loop?.Pause(this); return; }
        if (_loop != null) { _loop.Resume(this); return; }
        _loop = Build();
        _loop.Begin(this, true);
    }

    // Use the real physical-key examples in both directions. The two side slots
    // represent screen positions, not logical order, so RTL never flips the key.
    private const double SceneSeconds = 5.6;
    private static readonly (string Title, string Left, string Mistake, string Result, string Right)[] Examples =
    [
        ("اصلاح عبارت به فارسی", "", "sghl , nv,n", "سلام و درود", ""),
        ("واژهٔ انتخابی به انگلیسی", "Say", "اثممخ", "hello", "to me"),
        ("اصلاح عبارت به انگلیسی", "", "اثممخ صخقمی", "hello world", ""),
        ("واژهٔ انتخابی به فارسی", "کردم", "sghl", "سلام", "به او")
    ];

    private Storyboard Build()
    {
        var duration = SceneSeconds * Examples.Length;
        var s = new Storyboard { Duration = TimeSpan.FromSeconds(duration), RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(s, 30);
        static KeyTime At(double sec) => KeyTime.FromTimeSpan(TimeSpan.FromSeconds(sec));
        void Track(Timeline line, string target, DependencyProperty property)
        {
            // Resolve actual transforms in this control's namescope, not timeline clones.
            Storyboard.SetTargetName(line, target);
            Storyboard.SetTargetProperty(line, new PropertyPath(property));
            s.Children.Add(line);
        }
        void Curve(string target, DependencyProperty property, params (double t, double v)[] frames)
        {
            var line = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(SceneSeconds), RepeatBehavior = RepeatBehavior.Forever };
            foreach (var (t, v) in frames) line.KeyFrames.Add(new LinearDoubleKeyFrame(v, At(t)));
            Track(line, target, property);
        }
        void Text(System.Windows.Controls.TextBlock target, Func<int, string> value)
        {
            var line = new StringAnimationUsingKeyFrames();
            for (int i=0; i<Examples.Length; i++)
                line.KeyFrames.Add(new DiscreteStringKeyFrame(value(i), At(i * SceneSeconds)));
            Track(line, target.Name, System.Windows.Controls.TextBlock.TextProperty);
        }
        Text(Caption, i => Examples[i].Title);
        Text(LeftText, i => Examples[i].Left);
        Text(RightText, i => Examples[i].Right);
        var text = new StringAnimationUsingKeyFrames();
        var selection = new DoubleAnimationUsingKeyFrames();
        var slot = new DoubleAnimationUsingKeyFrames();
        for (int i=0; i<Examples.Length; i++)
        {
            double start = i * SceneSeconds;
            var sample = Examples[i];
            bool selected = sample.Left.Length > 0;
            // Reserve the same width throughout typing and replacement, even for different scripts.
            slot.KeyFrames.Add(new DiscreteDoubleKeyFrame(selected ? 74 : 164, At(start)));
            text.KeyFrames.Add(new DiscreteStringKeyFrame("", At(start)));
            for (int n=1; n<=sample.Mistake.Length; n++)
                text.KeyFrames.Add(new DiscreteStringKeyFrame(sample.Mistake[..n], At(start + .22 + 1.12*n/sample.Mistake.Length)));
            text.KeyFrames.Add(new DiscreteStringKeyFrame(sample.Result, At(start+3.29)));
            selection.KeyFrames.Add(new LinearDoubleKeyFrame(0, At(start+1.95)));
            selection.KeyFrames.Add(new LinearDoubleKeyFrame(selected ? 1 : 0, At(start+2.18)));
            selection.KeyFrames.Add(new LinearDoubleKeyFrame(selected ? 1 : 0, At(start+3.14)));
            selection.KeyFrames.Add(new LinearDoubleKeyFrame(0, At(start+3.28)));
        }
        Track(slot, nameof(WordSlot), WidthProperty);
        Track(text, nameof(Example), System.Windows.Controls.TextBlock.TextProperty);
        Track(selection, nameof(Selection), OpacityProperty);
        // Only the central glyphs move at correction time. Neighbours fade only between stories.
        Curve(nameof(Scene), OpacityProperty, (0,0),(.22,1),(5.13,1),(5.54,0));
        Curve(nameof(Caption), OpacityProperty, (0,0),(.24,1),(5.13,1),(5.54,0));
        Curve(nameof(Word), OpacityProperty, (0,1),(3.1,1),(3.26,0),(3.32,0),(3.56,1));
        Curve(nameof(Slide), TranslateTransform.YProperty, (0,0),(3.1,0),(3.26,-6),(3.32,7),(3.56,0));
        Curve(nameof(Wrong), OpacityProperty, (0,0),(1.39,0),(1.58,1),(3.09,1),(3.26,0));
        Curve(nameof(Correct), OpacityProperty, (0,0),(3.42,0),(3.61,1),(5.25,1),(5.51,0));
        Curve(nameof(SuccessWash), OpacityProperty, (0,0),(3.3,0),(3.56,1),(4.95,.24),(5.4,0));
        Curve(nameof(Depth), TranslateTransform.YProperty, (0,0),(2.62,0),(2.8,4),(3.27,4),(3.48,0));
        Curve(nameof(LitKey), OpacityProperty, (0,0),(2.61,0),(2.78,1),(3.38,1),(3.56,0));
        Curve(nameof(Chord), OpacityProperty, (0,1),(2.61,1),(2.78,0),(3.38,0),(3.56,1));
        Curve(nameof(PressedChord), OpacityProperty, (0,0),(2.61,0),(2.78,1),(3.38,1),(3.56,0));
        Curve(nameof(Ripple), OpacityProperty, (0,0),(2.75,0),(2.87,1),(3.49,0));
        foreach (var axis in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
        {
            Curve(nameof(WrongPop),axis,(0,.65),(1.39,.65),(1.6,1.12),(1.74,1));
            Curve(nameof(CorrectPop),axis,(0,.6),(3.42,.6),(3.63,1.17),(3.8,1));
            Curve(nameof(Press),axis,(0,1),(2.62,1),(2.8,.91),(3.27,.91),(3.46,1.03),(3.6,1));
            Curve(nameof(Spread),axis,(0,.91),(2.75,.91),(3.49,1.32));
        }
        var progress = new DoubleAnimation(0,1,TimeSpan.FromSeconds(duration));
        Track(progress, nameof(Progress), ScaleTransform.ScaleXProperty);
        var fade = new DoubleAnimationUsingKeyFrames();
        foreach (var (time, alpha) in new[] { (0d,0d),(.25,1d),(duration-.35,1d),(duration-.09,0d),(duration,0d) })
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(alpha,At(time)));
        Track(fade, nameof(ProgressOwner), OpacityProperty);
        return s;
    }
}
