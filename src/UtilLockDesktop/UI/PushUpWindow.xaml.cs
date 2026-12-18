using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using UtilLock.Desktop.Core;
using UtilLock.Desktop.Platform;

namespace UtilLock.Desktop.UI;

/// <summary>
/// The push-up counter. Opened from the alarm card it also decides when the alarm makes noise: quiet
/// while the camera sees someone, ringing otherwise. Without that job (the 100 push-ups to get out
/// of the protection) it is silent. Both have a button that skips the push-ups, for testing.
/// </summary>
public partial class PushUpWindow : Window
{
    private static readonly TimeSpan DoneFor = TimeSpan.FromSeconds(1.4);
    /// <summary>The camera is not left on for ever.</summary>
    private static readonly TimeSpan SessionLimit = TimeSpan.FromMinutes(60);

    private readonly ICameraFeed _camera;
    private readonly PushUpSession _session;
    private readonly Action<bool>? _sound;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer _close = new() { Interval = DoneFor };
    private readonly long _openedAt = Now;
    private CameraStatus _status = new(CameraState.Loading);
    private (bool Highlight, CameraCard? Card) _shown;
    private int _frames;
    private long _framesSince = Now;
    private double _rate;

    /// <summary>All the push-ups were done.</summary>
    public bool Completed => _session.State.Done;

    /// <summary>The "solo pruebas" button was pressed.</summary>
    public bool Skipped { get; private set; }

    private static long Now => Environment.TickCount64;

    /// <param name="sound">Switches the alarm noise; null when there is no alarm.</param>
    internal PushUpWindow(ICameraFeed camera, int target, Action<bool>? sound)
    {
        _camera = camera;
        _sound = sound;
        _session = new PushUpSession(target, _openedAt);
        InitializeComponent();

        CameraHost.Content = camera.View;
        Back.Content = sound is null ? "Cancelar (la protección sigue activa)" : "Volver";
        TestOff.Content = sound is null ? "Saltar flexiones (solo pruebas)" : "Quitar alarma (solo pruebas)";
        Back.Click += (_, _) => Close();
        TestOff.Click += (_, _) => { Skipped = true; Close(); };
        OtherCamera.Click += (_, _) => _camera.NextCamera();
        camera.Status += OnStatus;
        camera.Frame += OnFrame;
        _tick.Tick += (_, _) => Tick();
        _close.Tick += (_, _) => Close();
        DepthTrack.SizeChanged += (_, _) => ShowDepth();
        Loaded += async (_, _) =>
        {
            _tick.Start();
            await _camera.StartAsync();
        };

        if (BlockModal.Offset == 0)
        {
            WindowState = WindowState.Maximized;
            Topmost = true;
        }
        else
        {
            // The preview and the self test draw it off the screen.
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Top = BlockModal.Offset;
            ShowInTaskbar = ShowActivated = false;
        }
        Refresh();
    }

    private void OnStatus(CameraStatus status)
    {
        _status = status;
        if (status.State == CameraState.Ready) _session.CameraReady(Now);
        OtherCamera.Visibility = status.Cameras > 1 ? Visibility.Visible : Visibility.Collapsed;
        // The page just started: tell it again what to draw.
        _shown = default;
        Refresh();
    }

    private void OnFrame(PoseFrame frame)
    {
        if (Completed) return;
        _frames++;
        _session.OnFrame(frame, Now);
        if (Completed)
        {
            _sound?.Invoke(false);
            _close.Start();
        }
        Refresh();
    }

    private void Tick()
    {
        var elapsed = Now - _framesSince;
        if (elapsed >= 1000)
        {
            _rate = _frames * 1000.0 / elapsed;
            _frames = 0;
            _framesSince = Now;
        }
        _sound?.Invoke(_session.AlarmShouldSound(Now));
        if (_sound is null && Now - _openedAt > SessionLimit.TotalMilliseconds) Close();
        else Refresh();
    }

    private void Refresh()
    {
        var state = _session.State;
        var countdown = _session.Countdown(Now);
        Counter.Text = $"Push-ups: {state.Count} / {state.Target}";

        var (title, hint) = _status.State switch
        {
            _ when state.Done => ("¡Listo!", _sound is null ? "Hecho." : "Alarma apagada."),
            CameraState.Loading => ("Preparando la cámara…", "Un momento."),
            CameraState.NoCamera => ("No encuentro ninguna cámara",
                "Conecta tu móvil en Configuración › Bluetooth y dispositivos › Dispositivos móviles › " +
                "Administrar dispositivos. Aparecerá aquí solo."),
            CameraState.Denied => ("Windows no deja usar la cámara",
                "Actívalo en Configuración › Privacidad y seguridad › Cámara, también para las aplicaciones de escritorio."),
            CameraState.Busy => ("La cámara está ocupada", "Cierra la otra aplicación que la esté usando."),
            CameraState.Error => ("La cámara no arrancó", _status.Detail),
            _ when countdown > 0 => ("¡Prepárate!", "Colócate frente a la cámara en posición de flexión."),
            _ => (PushUpSession.Title(state), PushUpSession.Hint(state)),
        };
        Guide.Text = title;
        Hint.Text = hint;

        var deep = state.Depth >= 1f;
        Guide.Foreground = deep ? System.Windows.Media.Brushes.Turquoise : (System.Windows.Media.Brush)FindResource("Orange");
        Diagnostics.Text = _status.State != CameraState.Ready ? "" :
            $"{_status.Label} · {_rate:0} imágenes/s · profundidad {state.Depth?.ToString("0.00") ?? "--"} · " +
            $"manos {(state.HandsInView ? "sí" : "no")}";
        ShowDepth();

        CameraCard? card = state.Done ? new("¡Listo!", _sound is null ? "Hecho" : "Alarma apagada")
            : countdown > 0 ? new("¡Prepárate!", "Colócate frente a la cámara en posición de flexión", countdown.ToString()!)
            : null;
        if (_shown == (deep, card)) return;
        _shown = (deep, card);
        _camera.Show(deep, card);
    }

    private void ShowDepth()
    {
        var depth = _session.State.Depth ?? 0f;
        DepthFill.Height = DepthTrack.ActualHeight * Math.Clamp(depth, 0f, 1f);
        DepthFill.Background = depth >= 1f ? System.Windows.Media.Brushes.Turquoise : (System.Windows.Media.Brush)FindResource("Orange");
    }

    protected override void OnClosed(EventArgs e)
    {
        _tick.Stop();
        _close.Stop();
        _camera.Status -= OnStatus;
        _camera.Frame -= OnFrame;
        CameraHost.Content = null;
        _camera.Dispose();
        base.OnClosed(e);
    }
}
