using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace UtilLock.Desktop.UI;

/// <summary>
/// Uli, the hedgehog, facing front. The drawing is a single picture; eyelids, mouth, shield,
/// accessories and particles are layers placed on top of it, in the picture's own 1024x1024 units.
/// </summary>
public sealed class UliView : Grid
{
    private sealed record Act(string Name, double Seconds, double Peak, string[] Says, Action Run);

    private const double BodyLeft = 88, BodyTop = 150;

    private readonly Canvas _stage = new() { Width = 1200, Height = 1200 };
    private readonly Canvas _body = new() { Width = 1024, Height = 1024 };
    private readonly Canvas _effects = new() { Width = 1200, Height = 1200, IsHitTestVisible = false };

    // One transform per motion so that they add up instead of replacing each other.
    private readonly ScaleTransform _breath = new() { CenterX = 512, CenterY = 975 };
    private readonly ScaleTransform _squash = new() { CenterX = 512, CenterY = 975 };
    private readonly ScaleTransform _flip = new() { CenterX = 512, CenterY = 560 };
    private readonly RotateTransform _tilt = new() { CenterX = 512, CenterY = 975 };
    private readonly RotateTransform _spin = new() { CenterX = 512, CenterY = 560 };
    private readonly RotateTransform _look = new() { CenterX = 512, CenterY = 975 };
    private readonly TranslateTransform _move = new();

    private readonly ScaleTransform _shadowScale = new() { CenterX = 250, CenterY = 30 };
    private readonly ScaleTransform _shieldScale = new() { CenterX = 512, CenterY = 700 };
    private readonly TranslateTransform _glint = new(-400, 0);
    private readonly ScaleTransform _leftLid = new(1, 0), _rightLid = new(1, 0);
    private readonly Path _leftSleep, _rightSleep, _leftHappy, _rightHappy, _mouth;
    private readonly Canvas _glasses, _hat, _magnifier;
    private readonly Ellipse _leftBlush, _rightBlush;

    private readonly Border _bubble;
    private readonly TextBlock _bubbleText = new()
    {
        FontSize = 14,
        FontWeight = FontWeights.SemiBold,
        Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x10, 0x14, 0x2A)),
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
    };

    private readonly DispatcherTimer _next = new(), _blink = new();
    private readonly Random _random = new();
    private readonly List<Act> _acts;
    private readonly bool _motion = SystemParameters.ClientAreaAnimation;
    private DateTime _busyUntil;
    private bool _running;
    private int _clicks;
    private string _lastAct = "";

    /// <summary>Set false for the small copies that only react when told to.</summary>
    public bool Idle { get; set; } = true;

    /// <summary>Protection is off: now and then Uli asks to be switched on.</summary>
    public bool Waiting { get; set; }

    /// <summary>Speech bubbles only make sense on the big Uli.</summary>
    public bool Talks { get; set; } = true;

    public IReadOnlyList<(string Name, double Peak)> Acts => _acts.Select(a => (a.Name, a.Peak)).ToList();

    public UliView()
    {
        Background = System.Windows.Media.Brushes.Transparent;
        Cursor = System.Windows.Input.Cursors.Hand;
        System.Windows.Automation.AutomationProperties.SetName(this, "Uli, la mascota de UtilLock. Haz clic para que juegue.");

        var shadow = new Ellipse
        {
            Width = 500,
            Height = 60,
            Fill = new RadialGradientBrush(Argb("#99000000"), Argb("#00000000")),
            RenderTransform = _shadowScale,
        };
        Place(_stage, shadow, BodyLeft + 262, BodyTop + 945);

        _body.RenderTransform = new TransformGroup { Children = { _breath, _squash, _flip, _tilt, _spin, _look, _move } };
        Place(_stage, _body, BodyLeft, BodyTop);

        var picture = new BitmapImage(new Uri("pack://application:,,,/UtilLockDesktop;component/Assets/uli-front.png"));
        _body.Children.Add(Picture(picture));
        BuildShield(picture);

        _leftBlush = Blush(362, 372);
        _rightBlush = Blush(580, 372);
        BuildLid(_leftLid, 424.5, 357, "#FBC074", "#FECF89");
        BuildLid(_rightLid, 596.7, 356.5, "#FDCC85", "#FDDA9E");
        _leftSleep = Line("M 400,360 Q 424,384 449,360");
        _rightSleep = Line("M 572,360 Q 597,384 621,360");
        _leftHappy = Line("M 399,369 Q 424,331 450,369");
        _rightHappy = Line("M 571,369 Q 597,331 622,369");
        _mouth = BuildMouth();
        _glasses = BuildGlasses();
        _hat = BuildHat();
        _magnifier = BuildMagnifier();

        _stage.Children.Add(_effects);
        Children.Add(new Viewbox { Child = _stage });

        _bubble = new Border
        {
            Child = _bubbleText,
            Background = System.Windows.Media.Brushes.White,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 7, 14, 8),
            MaxWidth = 210,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Opacity = 0,
            IsHitTestVisible = false,
            RenderTransformOrigin = new System.Windows.Point(0.5, 1),
        };
        Children.Add(_bubble);

        _acts = BuildActs();
        _next.Tick += (_, _) => PlayRandom();
        _blink.Tick += (_, _) => Blink();
        IsVisibleChanged += (_, _) => Wake();
        Unloaded += (_, _) => Stop();
        MouseEnter += (_, _) => { if (!Busy) Hop(45, 0.45); };
        MouseLeftButtonDown += (_, _) => Poke();
    }

    // ---- what the app tells Uli ----

    /// <summary>A click shows the next trick.</summary>
    public void Poke()
    {
        if (!_motion) return;
        Run(_acts[_clicks++ % _acts.Count]);
    }

    /// <summary>Lean towards the pointer: -1 is far left, 1 far right.</summary>
    public void LookAt(double side)
    {
        if (!_motion) return;
        _look.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(Math.Clamp(side, -1, 1) * 4, TimeSpan.FromSeconds(0.35)));
    }

    public void Celebrate()
    {
        if (!_motion) return;
        Run(_acts.First(a => a.Name == "voltereta"));
        Wear(_hat, -420, 3.2);
        Burst(34, confetti: true);
        Say("¡Yo te cuido!", 2.6);
    }

    public void Guard()
    {
        if (!_motion) return;
        Run(_acts.First(a => a.Name == "escudo"));
        Say("¡Alto ahí!", 2);
    }

    public void Play(string name) => Run(_acts.First(a => a.Name == name));

    /// <summary>A long belly laugh with "JA" flying around.</summary>
    public void Laugh(double seconds)
    {
        if (!_motion) return;
        _busyUntil = DateTime.UtcNow.AddSeconds(seconds);
        EyesHappy(seconds);
        MouthOpen(seconds);

        var shake = new List<(double, double)>();
        var rock = new List<(double, double)>();
        var bounce = new List<(double, double)>();
        for (var i = 1; i * 0.16 < seconds; i++)
        {
            var at = i * 0.16;
            shake.Add((at, i % 2 == 0 ? 1.035 : 0.93));
            rock.Add((at, i % 6 < 3 ? -5 : 5));
            bounce.Add((at, i % 2 == 0 ? 0 : -26));
        }
        shake.Add((seconds, 1));
        rock.Add((seconds, 0));
        bounce.Add((seconds, 0));
        Animate(_squash, ScaleTransform.ScaleYProperty, [.. shake]);
        Animate(_tilt, RotateTransform.AngleProperty, [.. rock]);
        Animate(_move, TranslateTransform.YProperty, [.. bounce]);

        for (var i = 0; i * 0.3 < seconds - 0.8; i++)
            Float(Glyph("¡JA!", i % 2 == 0 ? "#FFC857" : "#FF9A4A", 84 + _random.Next(40)),
                i % 2 == 0 ? 60 : 930, 420 + _random.Next(260), i % 2 == 0 ? -70 : 70, -260, 1.1, i * 0.3);
    }

    // ---- mood ----

    private bool Busy => DateTime.UtcNow < _busyUntil;

    /// <summary>Starts the loops when Uli can be seen and stops them when not.</summary>
    private void Wake()
    {
        Stop();
        _busyUntil = default;
        if (!_motion || !IsVisible) return;

        _running = true;
        var breath = new DoubleAnimation(1, 1.018, TimeSpan.FromSeconds(1.4))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Timeline.SetDesiredFrameRate(breath, 30);
        _breath.BeginAnimation(ScaleTransform.ScaleYProperty, breath);

        if (!Idle) return;
        _blink.Interval = TimeSpan.FromSeconds(1.8);
        _blink.Start();
        _next.Interval = TimeSpan.FromSeconds(1.2);
        _next.Start();
    }

    private void Stop()
    {
        _next.Stop();
        _blink.Stop();
        if (!_running) return;
        _running = false;
        _breath.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _look.BeginAnimation(RotateTransform.AngleProperty, null);
    }

    private void PlayRandom()
    {
        _next.Interval = TimeSpan.FromSeconds(0.4);
        if (Busy) return;
        Act act;
        do act = _acts[_random.Next(_acts.Count)];
        while (act.Name == _lastAct);
        Run(act);
        // A short breather between tricks.
        _next.Interval = TimeSpan.FromSeconds(act.Seconds + 0.5 + _random.NextDouble() * 1.1);
    }

    private void Run(Act act)
    {
        if (!_motion) return;
        _lastAct = act.Name;
        _busyUntil = DateTime.UtcNow.AddSeconds(act.Seconds);
        act.Run();
        if (Waiting && _random.Next(4) == 0) Say("¡Actívame y te cuido!", Math.Max(1.8, act.Seconds));
        else if (act.Says.Length > 0 && (_random.Next(3) > 0 || _clicks > 0))
            Say(act.Says[_random.Next(act.Says.Length)], Math.Max(1.6, act.Seconds));
    }

    // ---- the repertoire ----

    private List<Act> BuildActs() =>
    [
        new("salto", 1.0, 0.42, ["¡Yuju!", "¡Hop!"], () => Hop(150, 1.0)),
        new("doble-salto", 1.6, 0.3, ["¡Uno, dos!"], () =>
        {
            Animate(_move, TranslateTransform.YProperty, (0.1, 0), (0.35, -100), (0.6, 0), (0.95, -170), (1.3, 0));
            Animate(_squash, ScaleTransform.ScaleYProperty, (0.1, 0.9), (0.35, 1.06), (0.6, 0.9), (0.95, 1.08), (1.3, 0.88), (1.5, 1));
            Animate(_shadowScale, ScaleTransform.ScaleXProperty, (0.35, 0.75), (0.6, 1), (0.95, 0.6), (1.3, 1));
        }),
        new("saludo", 1.8, 0.45, ["¡Hola!", "¡Aquí estoy!"], () =>
        {
            Animate(_tilt, RotateTransform.AngleProperty, (0.25, -11), (0.55, 9), (0.85, -11), (1.15, 9), (1.45, -6), (1.7, 0));
            EyesHappy(1.6);
        }),
        new("meneo", 1.0, 0.2, ["¡Brrr!"], () =>
            Animate(_move, TranslateTransform.XProperty, (0.08, -38), (0.18, 36), (0.28, -32), (0.38, 30),
                (0.48, -24), (0.58, 20), (0.7, -10), (0.85, 0))),
        new("baile", 3.2, 0.9, ["♪ La la la ♪", "¡A bailar!"], () =>
        {
            Animate(_tilt, RotateTransform.AngleProperty, (0.4, -13), (0.8, 13), (1.2, -13), (1.6, 13), (2.0, -13), (2.4, 13), (2.9, 0));
            Animate(_move, TranslateTransform.YProperty, (0.2, -55), (0.4, 0), (0.6, -55), (0.8, 0), (1.0, -55), (1.2, 0),
                (1.4, -55), (1.6, 0), (1.8, -55), (2.0, 0), (2.2, -55), (2.4, 0));
            EyesHappy(2.8);
            MouthOpen(2.8);
            for (var i = 0; i < 9; i++)
                Float(Glyph(i % 2 == 0 ? "♪" : "♫", i % 3 == 0 ? "#FFC857" : "#4CE0B3", 90),
                    i % 2 == 0 ? 130 : 990, 560, i % 2 == 0 ? -90 : 90, -360, 1.4, i * 0.27);
        }),
        new("giro", 1.3, 0.3, ["¡Mírame!"], () =>
        {
            Animate(_flip, ScaleTransform.ScaleXProperty, (0.2, 0.05), (0.4, -1), (0.6, -0.05), (0.8, 1), (0.95, 0.9), (1.1, 1));
            Hop(90, 1.1);
        }),
        new("voltereta", 1.5, 0.6, ["¡Weee!"], () =>
        {
            Animate(_spin, RotateTransform.AngleProperty, (0.2, 0), (1.0, 360), (1.01, 0));
            Animate(_move, TranslateTransform.YProperty, (0.15, 20), (0.6, -190), (1.05, 0), (1.2, -30), (1.35, 0));
            Animate(_squash, ScaleTransform.ScaleYProperty, (0.15, 0.85), (0.4, 1.05), (1.05, 0.86), (1.3, 1));
            Animate(_shadowScale, ScaleTransform.ScaleXProperty, (0.6, 0.55), (1.05, 1.05), (1.3, 1));
            EyesHappy(1.3);
        }),
        new("escudo", 1.6, 0.35, ["¡Escudo arriba!", "Por aquí no pasa nada"], () =>
        {
            Animate(_shieldScale, ScaleTransform.ScaleXProperty, (0.25, 1.17), (0.45, 1.1), (1.2, 1.12), (1.5, 1));
            Animate(_shieldScale, ScaleTransform.ScaleYProperty, (0.25, 1.17), (0.45, 1.1), (1.2, 1.12), (1.5, 1));
            Animate(_glint, TranslateTransform.XProperty, (0.3, -400), (1.0, 420), (1.01, -400));
            Animate(_squash, ScaleTransform.ScaleXProperty, (0.25, 1.05), (0.6, 1), (1.5, 1));
            Sparkle(330, 620, 0.35);
            Sparkle(880, 760, 0.55);
            Sparkle(760, 600, 0.8);
        }),
        new("guiño", 1.3, 0.4, ["¡Tú puedes!", "Te veo 😉"], () =>
        {
            Animate(_rightLid, ScaleTransform.ScaleYProperty, (0.12, 1), (0.95, 1), (1.1, 0));
            Animate(_rightHappy, OpacityProperty, (0.12, 1), (0.95, 1), (1.1, 0));
            Animate(_tilt, RotateTransform.AngleProperty, (0.25, 8), (0.95, 8), (1.2, 0));
            Sparkle(760, 420, 0.3);
        }),
        new("risa", 2.0, 0.6, ["¡Jajaja!"], () =>
        {
            EyesHappy(1.8);
            MouthOpen(1.8);
            Animate(_squash, ScaleTransform.ScaleYProperty, (0.15, 0.94), (0.3, 1.03), (0.45, 0.94), (0.6, 1.03),
                (0.75, 0.94), (0.9, 1.03), (1.05, 0.94), (1.2, 1.03), (1.35, 0.95), (1.6, 1));
        }),
        new("amor", 2.4, 1.0, ["¡Orgulloso de ti!", "Eres crack"], () =>
        {
            EyesHappy(2.2);
            foreach (var blush in new[] { _leftBlush, _rightBlush }) Animate(blush, OpacityProperty, (0.3, 1), (1.9, 1), (2.2, 0));
            Animate(_tilt, RotateTransform.AngleProperty, (0.5, -7), (1.2, 7), (1.9, -4), (2.2, 0));
            for (var i = 0; i < 10; i++)
                Float(Heart(56 + _random.Next(40)), 240 + _random.Next(680), 640, _random.Next(-90, 90), -470, 1.3, i * 0.14);
        }),
        new("gafas", 3.4, 1.4, ["Modo vigilante 😎", "Nada se me escapa"], () =>
        {
            Wear(_glasses, -520, 3.2);
            Animate(_tilt, RotateTransform.AngleProperty, (0.9, 0), (1.3, -7), (2.0, 7), (2.7, 0));
        }),
        new("patrulla", 3.4, 1.0, ["Reviso por aquí…", "Todo en orden"], () =>
        {
            Animate(_magnifier, OpacityProperty, (0.2, 1), (2.9, 1), (3.2, 0));
            Animate((TranslateTransform)_magnifier.RenderTransform, TranslateTransform.XProperty,
                (0.3, 0), (1.1, 175), (2.0, 0), (2.7, 175), (3.2, 100));
            Animate(_look, RotateTransform.AngleProperty, (0.4, -8), (1.3, 8), (2.2, -8), (3.0, 0));
        }),
        new("cucu", 2.2, 0.55, ["¡Cucú!"], () =>
        {
            Animate(_move, TranslateTransform.YProperty, (0.35, 420), (0.95, 430), (1.3, -110), (1.55, 0), (1.7, -25), (1.85, 0));
            Animate(_squash, ScaleTransform.ScaleYProperty, (0.35, 0.55), (0.95, 0.5), (1.3, 1.12), (1.55, 0.9), (1.85, 1));
            Animate(_body, OpacityProperty, (0.3, 0.25), (0.95, 0.25), (1.2, 1));
        }),
        new("bostezo", 2.6, 1.1, ["Uaaah… sigo despierto"], () =>
        {
            Animate(_squash, ScaleTransform.ScaleYProperty, (0.9, 1.09), (1.6, 1.09), (2.3, 1));
            Animate(_tilt, RotateTransform.AngleProperty, (0.9, -6), (1.6, -6), (2.3, 0));
            EyesShut(2.1);
            MouthOpen(2.0);
        }),
        new("estornudo", 2.0, 0.95, ["¡Achís!"], () =>
        {
            Animate(_tilt, RotateTransform.AngleProperty, (0.5, -9), (0.75, -12), (0.9, 12), (1.2, -3), (1.5, 0));
            Animate(_squash, ScaleTransform.ScaleYProperty, (0.75, 1.07), (0.9, 0.82), (1.15, 1.05), (1.4, 1));
            EyesShut(1.4);
            MouthOpen(0.4, 0.75);
            for (var i = 0; i < 14; i++) Sparkle(470 + _random.Next(260), 640 + _random.Next(120), 0.9 + _random.NextDouble() * 0.15, 30);
        }),
        new("gelatina", 1.4, 0.2, ["¡Boing!"], () =>
        {
            Animate(_squash, ScaleTransform.ScaleXProperty, (0.18, 1.22), (0.36, 0.86), (0.54, 1.12), (0.72, 0.94), (0.9, 1.04), (1.1, 1));
            Animate(_squash, ScaleTransform.ScaleYProperty, (0.18, 0.78), (0.36, 1.16), (0.54, 0.89), (0.72, 1.07), (0.9, 0.97), (1.1, 1));
        }),
        new("siesta", 3.4, 2.0, ["Zzz…"], () =>
        {
            EyesShut(3.0);
            Animate(_tilt, RotateTransform.AngleProperty, (0.6, 6), (2.7, 6), (3.2, 0));
            for (var i = 0; i < 4; i++)
                Float(Glyph(i % 2 == 0 ? "z" : "Z", "#AFB3CC", 70 + i * 18), 800, 330, 170, -300, 2.0, 0.3 + i * 0.45);
        }),
        new("estrellas", 2.0, 0.6, ["¡Brillando!", "¡Qué buen día!"], () =>
        {
            EyesHappy(1.5);
            Hop(110, 1.0);
            Burst(22, confetti: false);
        }),
    ];

    // ---- building blocks of the motions ----

    private void Hop(double height, double seconds)
    {
        Animate(_move, TranslateTransform.YProperty, (seconds * 0.15, 0), (seconds * 0.45, -height), (seconds * 0.75, 0));
        Animate(_squash, ScaleTransform.ScaleYProperty, (seconds * 0.15, 0.88), (seconds * 0.4, 1.09),
            (seconds * 0.75, 0.9), (seconds, 1));
        Animate(_squash, ScaleTransform.ScaleXProperty, (seconds * 0.15, 1.08), (seconds * 0.4, 0.95),
            (seconds * 0.75, 1.06), (seconds, 1));
        Animate(_shadowScale, ScaleTransform.ScaleXProperty, (seconds * 0.45, 1 - height / 450), (seconds * 0.75, 1));
    }

    private void EyesShut(double seconds)
    {
        foreach (var lid in new[] { _leftLid, _rightLid })
            Animate(lid, ScaleTransform.ScaleYProperty, (0.14, 1), (seconds, 1), (seconds + 0.14, 0));
        foreach (var line in new[] { _leftSleep, _rightSleep })
            Animate(line, OpacityProperty, (0.14, 1), (seconds, 1), (seconds + 0.1, 0));
    }

    private void EyesHappy(double seconds)
    {
        foreach (var lid in new[] { _leftLid, _rightLid })
            Animate(lid, ScaleTransform.ScaleYProperty, (0.1, 1), (seconds, 1), (seconds + 0.12, 0));
        foreach (var line in new[] { _leftHappy, _rightHappy })
            Animate(line, OpacityProperty, (0.1, 1), (seconds, 1), (seconds + 0.08, 0));
    }

    private void MouthOpen(double seconds, double delay = 0) =>
        Animate(_mouth, OpacityProperty, (delay + 0.01, 0), (delay + 0.12, 1), (delay + seconds, 1), (delay + seconds + 0.1, 0));

    private void Blink()
    {
        _blink.Interval = TimeSpan.FromSeconds(1.6 + _random.NextDouble() * 2.6);
        if (Busy) return;
        var twice = _random.Next(4) == 0;
        foreach (var lid in new[] { _leftLid, _rightLid })
            if (twice) Animate(lid, ScaleTransform.ScaleYProperty, (0.07, 1), (0.16, 0), (0.25, 1), (0.34, 0));
            else Animate(lid, ScaleTransform.ScaleYProperty, (0.08, 1), (0.18, 0));
    }

    private void Wear(Canvas accessory, double from, double seconds)
    {
        var drop = (TranslateTransform)accessory.RenderTransform;
        Animate(accessory, OpacityProperty, (0.01, 1), (seconds - 0.3, 1), (seconds, 0));
        Animate(drop, TranslateTransform.YProperty, (0.001, from), (0.55, 22), (0.7, -14), (0.85, 0),
            (seconds - 0.45, 0), (seconds, from));
    }

    private void Say(string text, double seconds)
    {
        if (!Talks) return;
        _bubbleText.Text = text;
        var pop = new ScaleTransform(1, 1);
        _bubble.RenderTransform = pop;
        Animate(_bubble, OpacityProperty, (0.15, 1), (seconds, 1), (seconds + 0.25, 0));
        Animate(pop, ScaleTransform.ScaleXProperty, (0.001, 0.4), (0.22, 1.08), (0.32, 1));
        Animate(pop, ScaleTransform.ScaleYProperty, (0.001, 0.4), (0.22, 1.08), (0.32, 1));
    }

    /// <summary>Moves through (second, value) points and then returns to the resting value.</summary>
    private static void Animate(IAnimatable target, DependencyProperty property, params (double At, double Value)[] points)
    {
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        foreach (var (at, value) in points)
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(at)),
                new SineEase { EasingMode = EasingMode.EaseInOut }));
        target.BeginAnimation(property, animation);
    }

    // ---- particles ----

    private void Float(FrameworkElement thing, double x, double y, double dx, double dy, double seconds, double delay)
    {
        var shift = new TranslateTransform();
        thing.RenderTransform = shift;
        thing.Opacity = 0;
        Place(_effects, thing, x, y);
        var begin = TimeSpan.FromSeconds(delay);
        var time = TimeSpan.FromSeconds(seconds);
        shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, dx, time) { BeginTime = begin });
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dy, time)
        {
            BeginTime = begin,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut },
        });
        var fade = new DoubleAnimationUsingKeyFrames
        {
            BeginTime = begin,
            KeyFrames =
            {
                new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.2)),
                new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.65)),
                new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)),
            },
            Duration = time,
        };
        fade.Completed += (_, _) => _effects.Children.Remove(thing);
        thing.BeginAnimation(OpacityProperty, fade);
    }

    private void Sparkle(double x, double y, double delay, double size = 80)
    {
        var star = new Path
        {
            Data = Geometry.Parse("M 50,0 C 56,36 64,44 100,50 C 64,56 56,64 50,100 C 44,64 36,56 0,50 C 36,44 44,36 50,0 Z"),
            Fill = Brush(_random.Next(2) == 0 ? "#FFE0A3" : "#FFC857"),
            Stretch = Stretch.Uniform,
            Width = size,
            Height = size,
        };
        Float(star, x, y, _random.Next(-40, 40), -90, 0.8, delay);
    }

    private void Burst(int count, bool confetti)
    {
        string[] colors = ["#FF7A2F", "#FFC857", "#4CE0B3", "#FF6B8A", "#8FA8FF"];
        for (var i = 0; i < count; i++)
        {
            var angle = Math.PI * 2 * i / count;
            var reach = 380 + _random.Next(220);
            FrameworkElement piece = confetti
                ? new System.Windows.Shapes.Rectangle
                {
                    Width = 26,
                    Height = 44,
                    RadiusX = 6,
                    RadiusY = 6,
                    Fill = Brush(colors[i % colors.Length]),
                    LayoutTransform = new RotateTransform(_random.Next(180)),
                }
                : Glyph("★", colors[i % colors.Length], 50 + _random.Next(50));
            Float(piece, 570, 620, Math.Cos(angle) * reach, Math.Sin(angle) * reach, 1.2, _random.NextDouble() * 0.2);
        }
    }

    private static TextBlock Glyph(string text, string color, double size) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = FontWeights.Bold,
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI Symbol"),
        Foreground = Brush(color),
    };

    private static Path Heart(double size) => new()
    {
        Data = Geometry.Parse("M 50,90 C 0,55 0,15 27,12 C 42,11 50,24 50,28 C 50,24 58,11 73,12 C 100,15 100,55 50,90 Z"),
        Fill = Brush("#FF6B8A"),
        Stretch = Stretch.Uniform,
        Width = size,
        Height = size,
    };

    // ---- layers on top of the picture ----

    private static System.Windows.Controls.Image Picture(BitmapImage source)
    {
        var image = new System.Windows.Controls.Image { Source = source, Width = 1024, Height = 1024 };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    /// <summary>A copy of the shield and hands that can grow out of the drawing, plus a passing glint.</summary>
    private void BuildShield(BitmapImage picture)
    {
        var outline = Geometry.Parse("M 512,490 L 708,570 C 722,710 684,852 512,952 C 340,852 302,710 316,570 Z");
        var withHands = new GeometryGroup
        {
            FillRule = FillRule.Nonzero,
            Children =
            {
                outline,
                new EllipseGeometry(new System.Windows.Point(316, 668), 54, 72),
                new EllipseGeometry(new System.Windows.Point(708, 668), 54, 72),
            },
        };
        var shield = new Canvas { Width = 1024, Height = 1024, RenderTransform = _shieldScale };
        var copy = Picture(picture);
        copy.Clip = withHands;
        shield.Children.Add(copy);

        var shine = new Canvas { Width = 1024, Height = 1024, Clip = outline };
        shine.Children.Add(new Polygon
        {
            Points = [new(470, 470), new(560, 470), new(400, 980), new(310, 980)],
            Fill = Brush("#66FFFFFF"),
            RenderTransform = _glint,
        });
        shield.Children.Add(shine);
        _body.Children.Add(shield);
    }

    private void BuildLid(ScaleTransform close, double x, double y, string top, string bottom)
    {
        close.CenterY = 0;
        var lid = new Ellipse
        {
            Width = 60,
            Height = 72,
            Fill = new LinearGradientBrush(Argb(top), Argb(bottom), 90),
            RenderTransform = close,
        };
        Place(_body, lid, x - 30, y - 36);
    }

    private Path Line(string data)
    {
        var line = new Path
        {
            Data = Geometry.Parse(data),
            Stroke = Brush("#1A1210"),
            StrokeThickness = 10,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Opacity = 0,
        };
        _body.Children.Add(line);
        return line;
    }

    private Path BuildMouth()
    {
        var mouth = new Path
        {
            Data = Geometry.Parse("M 457,429 Q 511,442 565,429 Q 562,494 511,494 Q 460,494 457,429 Z"),
            // Tongue at the bottom of the open mouth.
            Fill = new RadialGradientBrush
            {
                GradientOrigin = new(0.5, 1),
                Center = new(0.5, 1),
                RadiusX = 0.55,
                RadiusY = 0.55,
                GradientStops =
                {
                    new(Argb("#FF7080"), 0), new(Argb("#FF7080"), 0.75), new(Argb("#4A1420"), 0.8),
                },
            },
            Stroke = Brush("#1A1210"),
            StrokeThickness = 9,
            StrokeLineJoin = PenLineJoin.Round,
            Opacity = 0,
        };
        _body.Children.Add(mouth);
        return mouth;
    }

    private Ellipse Blush(double x, double y)
    {
        var blush = new Ellipse
        {
            Width = 74,
            Height = 52,
            Fill = new RadialGradientBrush(Argb("#CCFF4F6D"), Argb("#00FF4F6D")),
            Opacity = 0,
        };
        Place(_body, blush, x - 4, y);
        return blush;
    }

    private Canvas BuildGlasses()
    {
        var glasses = new Canvas { Opacity = 0, RenderTransform = new TranslateTransform() };
        foreach (var x in new[] { 355.0, 535.0 })
        {
            Place(glasses, new System.Windows.Shapes.Rectangle
            {
                Width = 134,
                Height = 96,
                RadiusX = 40,
                RadiusY = 40,
                Fill = new LinearGradientBrush(Argb("#2F3C6A"), Argb("#05060E"), 60),
                Stroke = Brush("#FF7A2F"),
                StrokeThickness = 10,
            }, x, 310);
            glasses.Children.Add(new Path
            {
                Data = Geometry.Parse($"M {x + 24},352 L {x + 56},326"),
                Stroke = Brush("#99FFFFFF"),
                StrokeThickness = 10,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            });
        }
        glasses.Children.Add(new Path { Data = Geometry.Parse("M 489,345 Q 512,328 535,345"), Stroke = Brush("#FF7A2F"), StrokeThickness = 10 });
        _body.Children.Add(glasses);
        return glasses;
    }

    private Canvas BuildHat()
    {
        var hat = new Canvas { Opacity = 0, RenderTransform = new TranslateTransform() };
        var cone = Geometry.Parse("M 402,110 L 512,-118 L 622,110 Q 512,150 402,110 Z");
        hat.Children.Add(new Path { Data = cone, Fill = Brush("#FF7A2F") });
        var stripes = new Canvas { Clip = cone };
        foreach (var y in new[] { -40.0, 40.0 })
            stripes.Children.Add(new Path { Data = Geometry.Parse($"M 380,{y + 40} L 640,{y - 30}"), Stroke = Brush("#FFC857"), StrokeThickness = 30 });
        hat.Children.Add(stripes);
        Place(hat, new Ellipse { Width = 62, Height = 62, Fill = Brush("#4CE0B3") }, 481, -156);
        _body.Children.Add(hat);
        return hat;
    }

    private Canvas BuildMagnifier()
    {
        var magnifier = new Canvas { Opacity = 0, RenderTransform = new TranslateTransform() };
        magnifier.Children.Add(new Path
        {
            Data = Geometry.Parse("M 462,420 L 530,500"),
            Stroke = Brush("#8A5A24"),
            StrokeThickness = 34,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        });
        Place(magnifier, new Ellipse
        {
            Width = 156,
            Height = 156,
            Fill = Brush("#338FF2D6"),
            Stroke = Brush("#FFC857"),
            StrokeThickness = 18,
        }, 347, 280);
        _body.Children.Add(magnifier);
        return magnifier;
    }

    private static void Place(Canvas canvas, UIElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        canvas.Children.Add(element);
    }

    private static System.Windows.Media.Color Argb(string color) =>
        (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color);

    private static SolidColorBrush Brush(string color) => new(Argb(color));
}
