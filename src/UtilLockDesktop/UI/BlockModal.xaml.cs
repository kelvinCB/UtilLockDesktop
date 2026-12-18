using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using UtilLock.Desktop.Core;
using UtilLock.Desktop.Platform;
using Forms = System.Windows.Forms;

namespace UtilLock.Desktop.UI;

/// <summary>
/// The fun "not this time" card over a dimmed screen. It never takes the keyboard: the watcher is
/// still sending Ctrl+W to the browser while this appears. With the alarm ringing it stays until
/// the alarm is switched off: by doing the push-ups, or with the test button.
/// </summary>
public partial class BlockModal : Window
{
    private const int ExStyle = -20, ToolWindow = 0x80, NoActivate = 0x08000000;
    private const uint NoActivatePosition = 0x0010;
    private static readonly nint TopMost = -1;
    private static readonly TimeSpan Life = TimeSpan.FromSeconds(3.6);

    /// <summary>Lets the preview draw the card without covering the user's screen.</summary>
    internal static int Offset { get; set; }

    private readonly DispatcherTimer _timer = new() { Interval = Life };
    private readonly DispatcherTimer _taunt = new() { Interval = TimeSpan.FromSeconds(5) };
    /// <summary>The alarm cannot ring for ever, whatever happens (as on Android).</summary>
    private readonly DispatcherTimer _limit = new() { Interval = TimeSpan.FromMinutes(15) };
    private readonly Func<IDisposable> _startAlarm;
    private readonly Func<ICameraFeed> _camera;
    private IDisposable? _sound;
    private PushUpWindow? _counter;

    /// <summary>
    /// An alarm is waiting to be switched off. It can be quiet for the moment: the counter silences
    /// it while the camera sees the person.
    /// </summary>
    public bool Ringing { get; private set; }

    [DllImport("user32.dll")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(nint window, int index, int value);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    internal BlockModal(Func<IDisposable> startAlarm, Func<ICameraFeed> camera)
    {
        _startAlarm = startAlarm;
        _camera = camera;
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle, ExStyle, GetWindowLong(handle, ExStyle) | ToolWindow | NoActivate);
        };
        _timer.Tick += (_, _) => Dismiss();
        _limit.Tick += (_, _) => Silence();
        _taunt.Tick += (_, _) => Play();
        MouseLeftButtonDown += (_, _) => { if (!Ringing) Dismiss(); };
        DoPushUps.Content = $"Haz {AlarmRules.Reps} push-ups";
        DoPushUps.Click += (_, _) => CountPushUps();
        TestOff.Click += (_, _) => Silence();
    }

    public void Announce(string reason)
    {
        Reason.Text = reason;
        // A block while the alarm rings leaves the alarm card as it is.
        if (Ringing) return;
        ShowAlarmControls(false);
        Hint.Text = "Cerré esa pestaña por ti. Clic para seguir.";
        Open();
        _timer.Start();
    }

    /// <summary>The card with the alarm: it rings until it is switched off.</summary>
    public void Ring(string reason, string hint)
    {
        Reason.Text = reason;
        if (Ringing) return;
        Ringing = true;
        Sound(true);
        ShowAlarmControls(true);
        Hint.Text = hint;
        Open();
        _taunt.Start();
        _limit.Start();
    }

    /// <summary>Stops the alarm, if any, and closes the card.</summary>
    public void Silence()
    {
        Ringing = false;
        _sound?.Dispose();
        _sound = null;
        _counter?.Close();
        Dismiss();
    }

    private void Sound(bool on)
    {
        if (!Ringing) return;
        if (on) _sound ??= _startAlarm();
        else
        {
            _sound?.Dispose();
            _sound = null;
        }
    }

    /// <summary>The card gives way to the counter, which takes over the alarm until it is closed.</summary>
    private void CountPushUps()
    {
        if (_counter is not null) return;
        _taunt.Stop();
        Hide();
        var counter = _counter = new PushUpWindow(_camera(), AlarmRules.Reps, Sound);
        counter.Closed += (_, _) =>
        {
            _counter = null;
            if (!Ringing) return;
            if (counter.Completed || counter.Skipped) Silence();
            else
            {
                // Left half way: the alarm is still on.
                Sound(true);
                Open();
                _taunt.Start();
            }
        };
        counter.Show();
    }

    private void ShowAlarmControls(bool alarm)
    {
        AlarmPanel.Visibility = alarm ? Visibility.Visible : Visibility.Collapsed;
        CountdownBar.Visibility = alarm ? Visibility.Collapsed : Visibility.Visible;
        Mascot.Width = Mascot.Height = alarm ? 250 : 300;
        Cursor = alarm ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.Hand;
    }

    private void Open()
    {
        // Cover the screen where the blocked browser is.
        var screen = Forms.Screen.FromHandle(GetForegroundWindow()).Bounds;

        var handle = new WindowInteropHelper(this).EnsureHandle();
        SetWindowPos(handle, TopMost, screen.X + Offset, screen.Y, screen.Width, screen.Height, NoActivatePosition);
        Show();
        SetWindowPos(handle, TopMost, screen.X + Offset, screen.Y, screen.Width, screen.Height, NoActivatePosition);

        _timer.Stop();
        Play();
    }

    private void Play()
    {
        Countdown.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0, Life));
        if (!SystemParameters.ClientAreaAnimation) return;

        Backdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.2)));

        // The card drops in, bounces and then shakes its head: no, no, no.
        var bounce = new ElasticEase { Oscillations = 2, Springiness = 5 };
        var grow = new DoubleAnimation(0.5, 1, TimeSpan.FromSeconds(0.7)) { EasingFunction = bounce };
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        CardMove.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-280, 0, TimeSpan.FromSeconds(0.55)) { EasingFunction = new BounceEase { Bounces = 2, Bounciness = 3 } });
        CardTilt.BeginAnimation(RotateTransform.AngleProperty, Keys(0.55, -5, 0.7, 5, 0.85, -4, 1.0, 3, 1.15, -1.5, 1.3, 0));
        var shake = Keys(0.55, -18, 0.7, 18, 0.85, -12, 1.0, 9, 1.15, -4, 1.3, 0);
        CardMove.BeginAnimation(TranslateTransform.XProperty, shake);

        var stamp = Keys(0.001, 2.6, 0.25, 2.6, 0.5, 0.9, 0.62, 1.08, 0.75, 1);
        HeadlineScale.BeginAnimation(ScaleTransform.ScaleXProperty, stamp);
        HeadlineScale.BeginAnimation(ScaleTransform.ScaleYProperty, stamp);

        Mascot.Laugh(Life.TotalSeconds - 0.3);
    }

    private static DoubleAnimationUsingKeyFrames Keys(params double[] timeValue)
    {
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        for (var i = 0; i < timeValue.Length; i += 2)
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(timeValue[i + 1], KeyTime.FromTimeSpan(TimeSpan.FromSeconds(timeValue[i]))));
        return animation;
    }

    private void Dismiss()
    {
        _timer.Stop();
        _taunt.Stop();
        _limit.Stop();
        Hide();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 is not a way out of the alarm.
        e.Cancel = Ringing;
        base.OnClosing(e);
    }
}
