using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UtilLock.Desktop.Core;
using UtilLock.Desktop.Platform;

namespace UtilLock.Desktop.UI;

/// <summary>
/// Design and smoke test aid: drives the real window with pretend system actions and saves a picture
/// of each state. Nothing on the computer is changed.
/// </summary>
internal static class Preview
{
    private sealed class FakeActions(AppConfig? initial = null, bool realWatcher = false) : IAppActions
    {
        private AppConfig _config = initial ?? new() { Domains = ["reddit.com", "ejemplo.com"] };
        private string? _applied;

        public AppConfig Load() => _config;
        public void Save(AppConfig config) => _config = config;
        public bool IsApplied() => _applied is not null;
        public bool IsStale(AppConfig config) => _applied is not null && _applied != Platform.SystemBlocker.SignatureOf(config);
        public bool HasSystemChanges() => _applied is not null;
        public async Task<bool> ApplyAsync()
        {
            await Task.Delay(900);
            _applied = Platform.SystemBlocker.SignatureOf(_config);
            return true;
        }
        public async Task<bool> RemoveAsync()
        {
            await Task.Delay(300);
            _applied = null;
            return true;
        }
        public void SetAutostart(bool enabled) { }
        public IDisposable StartWatcher(BlockRules rules, Action<string> blocked) =>
            realWatcher ? new SystemActions().StartWatcher(rules, blocked) : new Nothing();
        public void UpdateWatcher(IDisposable watcher, BlockRules rules) { }
        public int BlocksToday { get; private set; }
        public void CountBlock() => BlocksToday++;
        /// <summary>Alarms sounding right now; the preview never makes noise.</summary>
        public int Alarms { get; private set; }
        public IDisposable StartAlarm()
        {
            Alarms++;
            return new Released(() => Alarms--);
        }
        /// <summary>The camera of the counter that is open; the preview never switches a real one on.</summary>
        public FakeCamera Camera { get; private set; } = new();
        public ICameraFeed CreateCamera() => Camera = new FakeCamera();
        public int StopReps { get; set; }

        private sealed class Released(Action release) : IDisposable
        {
            public void Dispose() => release();
        }

        private sealed class Nothing : IDisposable
        {
            public void Dispose() { }
        }
    }

    /// <summary>Plays the part of the camera: the preview says where the shoulders are.</summary>
    private sealed class FakeCamera : ICameraFeed
    {
        public UIElement View { get; } = new Border { Child = new TextBlock
        {
            Text = "(aquí va la cámara)",
            Foreground = System.Windows.Media.Brushes.Gray,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        } };
        public event Action<CameraStatus>? Status;
        public event Action<PoseFrame>? Frame;
        public CameraCard? Card { get; private set; }
        public bool Off { get; private set; }

        public Task StartAsync() => Task.CompletedTask;
        public void Show(bool highlight, CameraCard? card) => Card = card;
        public void NextCamera() { }
        public void Dispose() => Off = true;

        public void Say(CameraState state) => Status?.Invoke(new(state, "Cámara de prueba", 1));

        /// <summary>A person with the hands on the floor and the shoulders at height y (of 480 px).</summary>
        public async Task See(float y, int milliseconds)
        {
            var frame = new PoseFrame(true,
                new FrontPose(new Landmark(300, y, 1), new Landmark(556, y, 1), HandsInView: true),
                new Landmark(250, 440, 1), new Landmark(606, 440, 1));
            for (var until = Environment.TickCount64 + milliseconds; Environment.TickCount64 < until;)
            {
                Frame?.Invoke(frame);
                await Task.Delay(80);
            }
        }

        public async Task PushUp()
        {
            foreach (var (y, time) in new[] { (260f, 150), (330f, 300), (260f, 150), (200f, 600) }) await See(y, time);
        }
    }

    private const int OffScreen = -30000;

    private static void Hide(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = OffScreen;
        window.ShowInTaskbar = false;
    }

    /// <summary>The real browser watcher behind the window, with the given rules and nothing else real.</summary>
    public static async Task<bool> WatchAsync(string configPath, int seconds, string resultPath)
    {
        var config = AppConfig.Load(configPath);
        config.Enabled = true;
        BlockModal.Offset = OffScreen;
        var window = new MainWindow(new FakeActions(config, realWatcher: true)) { ShowActivated = false };
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        var blocks = ((TextBlock)window.FindName("StatBlocks")!).Text;
        var modal = System.Windows.Application.Current.Windows.OfType<BlockModal>().SingleOrDefault();
        File.WriteAllText(resultPath, $"bloqueos={blocks} modal={modal is not null}");
        return modal is not null;
    }

    /// <summary>
    /// The real camera page inside the real counter window, off the screen, with the browser's pretend
    /// camera (a test pattern, or none at all). Checks that the detector loads and runs on this
    /// computer and that the page cannot reach the internet. No real camera is switched on.
    /// </summary>
    public static async Task<bool> CameraAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        var log = new List<string>();
        var passed = true;
        BlockModal.Offset = OffScreen;
        void Expect(bool condition, string what)
        {
            passed &= condition;
            log.Add((condition ? "ok    " : "FALLA ") + what);
        }
        static async Task<bool> Until(Func<bool> condition, int seconds)
        {
            for (var i = 0; i < seconds * 10 && !condition(); i++) await Task.Delay(100);
            return condition();
        }

        foreach (var cameras in new[] { 0, 1 })
        {
            var feed = new CameraFeed(Path.Combine(directory, $"navegador-{cameras}"),
                $"--use-fake-device-for-media-stream=device-count={cameras}");
            var statuses = new List<CameraStatus>();
            var frames = 0;
            var sound = false;
            var window = new PushUpWindow(feed, AlarmRules.Reps, on => sound = on);
            feed.Status += statuses.Add;
            long readyAt = 0, firstFrameAt = 0;
            feed.Status += s => { if (s.State == CameraState.Ready && readyAt == 0) readyAt = Environment.TickCount64; };
            feed.Frame += _ => { if (frames++ == 0) firstFrameAt = Environment.TickCount64; };
            window.Show();
            var guide = (TextBlock)window.FindName("Guide")!;

            var wanted = cameras == 0 ? CameraState.NoCamera : CameraState.Ready;
            Expect(await Until(() => statuses.Any(s => s.State == wanted), 60), $"con {cameras} cámaras llega a «{wanted}»");
            log.Add("      estados: " + string.Join(" | ", statuses.Select(s => $"{s.State} {s.Detail}".Trim()).Distinct()));
            if (cameras == 0)
            {
                await Task.Delay(2000);
                Expect(guide.Text == "No encuentro ninguna cámara" && sound, "lo dice y la alarma suena");
                Save(window, Path.Combine(directory, "sin-camara.png"));
            }
            else
            {
                Expect(await Until(() => frames >= 1, 60), "el detector analiza imágenes");
                log.Add($"      primera imagen analizada {firstFrameAt - readyAt} ms después de «Ready»");
                await Task.Delay(400);
                await Capture(feed, Path.Combine(directory, "cuenta-atras.png"));
                Expect(await Evaluate(feed, "document.getElementById('overlay').hidden ? '' : document.getElementById('overlay-title').textContent")
                    == "¡Prepárate!", "la cuenta atrás se ve sobre la cámara");
                var before = frames;
                await Task.Delay(5000);
                log.Add($"      {(frames - before) / 5.0:0.#} imágenes analizadas por segundo");
                Expect(frames - before >= 25, "a buen ritmo");
                Expect(guide.Text == "Muéstrame tus hombros" && sound, "sin nadie delante pide los hombros y suena");
                await Capture(feed, Path.Combine(directory, "camara.png"));
                Save(window, Path.Combine(directory, "ventana.png"));

                Expect(await Evaluate(feed, "fetch('https://example.com/').then(() => 'sale', () => 'bloqueado')") == "bloqueado",
                    "la página no puede salir a internet");
            }
            window.Close();
        }

        File.WriteAllLines(Path.Combine(directory, "resultado.txt"), log);
        return passed;

        static async Task<string?> Evaluate(CameraFeed feed, string expression)
        {
            var reply = await feed.Core!.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                JsonSerializer.Serialize(new { expression, awaitPromise = true, returnByValue = true }));
            using var result = JsonDocument.Parse(reply);
            return result.RootElement.GetProperty("result").GetProperty("value").GetString();
        }

        static async Task Capture(CameraFeed feed, string path)
        {
            await using var file = File.Create(path);
            await feed.Core!.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
        }
    }

    /// <summary>
    /// A click made through automation only queues: wait until the window has handled it, then give
    /// it time to move. A fixed pause alone is too short on a slow machine.
    /// </summary>
    private static async Task Clicked(int milliseconds)
    {
        await System.Windows.Application.Current.Dispatcher.InvokeAsync(static () => { },
            System.Windows.Threading.DispatcherPriority.Input);
        await Task.Delay(milliseconds);
    }

    public static async Task<bool> RunAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        var log = new List<string>();
        var passed = true;
        BlockModal.Offset = OffScreen;
        var actions = new FakeActions();
        var window = new MainWindow(actions) { ShowActivated = false };
        Hide(window);
        window.Show();

        T Find<T>(string name) where T : FrameworkElement => (T)window.FindName(name)!;
        void Expect(bool condition, string what)
        {
            passed &= condition;
            log.Add((condition ? "ok    " : "FALLA ") + what);
        }
        async Task Click(string name)
        {
            var peer = new ButtonAutomationPeer(Find<System.Windows.Controls.Button>(name));
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Clicked(250);
        }
        async Task Shot(string file, Window? target = null)
        {
            await Task.Delay(1400);
            Save(target ?? window, Path.Combine(directory, file));
        }

        var headline = Find<TextBlock>("Headline");
        var words = Find<WrapPanel>("Words");
        string FirstWord() => ((TextBlock)((StackPanel)((Border)words.Children[0]).Child).Children[0]).Text;

        await Shot("1-apagado.png");
        Expect(headline.Text == "Uli espera tu señal", "empieza apagado");
        Expect(FirstWord() == "••••••", "palabras ocultas");

        await Click("Toggle");
        await Shot("2-confirmar.png");
        Expect(Find<Grid>("Overlay").Visibility == Visibility.Visible, "pide confirmación");
        await Click("DialogOk");
        await Shot("3-activado.png");
        Expect(headline.Text == "Estás protegido", "activado");

        await Click("Eye");
        Expect(FirstWord() != "••••••", "el ojo enseña las palabras");
        await Click("Eye");
        Expect(FirstWord() == "••••••", "el ojo las vuelve a ocultar");

        Find<System.Windows.Controls.TextBox>("WordInput").Text = "prueba";
        await Click("AddWord");
        Expect(words.Children.Count == 6, "añade una palabra");
        Find<System.Windows.Controls.TextBox>("SiteInput").Text = "no es un sitio";
        await Click("AddSite");
        await Shot("4-cambios.png");
        Expect(Find<Border>("Banner").Visibility == Visibility.Visible, "avisa de cambios sin aplicar");
        Expect(Find<TextBlock>("SiteError").Visibility == Visibility.Visible, "rechaza un sitio mal escrito");
        await Click("Reapply");
        await Task.Delay(1200);
        Expect(Find<Border>("Banner").Visibility != Visibility.Visible, "aplicar quita el aviso");

        window.OnBlocked("palabra «prueba»");
        await Task.Delay(1400);
        var modal = System.Windows.Application.Current.Windows.OfType<BlockModal>().Single();
        Save(modal, Path.Combine(directory, "5-alarma.png"));
        Expect(((TextBlock)modal.FindName("Reason")!).Text == "Palabra prohibida", "el modal no escribe la palabra");
        Expect(Find<TextBlock>("StatBlocks").Text == "1", "cuenta el bloqueo");
        Expect(modal.Ringing && actions.Alarms == 1, "una palabra hace sonar la alarma");
        async Task Press(string name)
        {
            var peer = new ButtonAutomationPeer((System.Windows.Controls.Button)modal.FindName(name)!);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Clicked(300);
        }
        modal.Close();
        await Click("Toggle");
        Expect(modal.IsVisible && modal.Ringing && headline.Text == "Estás protegido", "con la alarma no se cierra ni se desactiva");
        static PushUpWindow? Counter() => System.Windows.Application.Current.Windows.OfType<PushUpWindow>().SingleOrDefault();
        static string Text(Window from, string name) => ((TextBlock)from.FindName(name)!).Text;
        static async Task<PushUpWindow> OpenedCounter()
        {
            for (var i = 0; i < 50 && Counter() is null; i++) await Task.Delay(100);
            return Counter() ?? throw new InvalidOperationException("No se abrió el contador de flexiones.");
        }
        // A slow machine can take longer than one fixed pause to react to a click.
        async Task ExpectTitle(string wanted, string what)
        {
            for (var i = 0; i < 50 && Text(window, "DialogTitle") != wanted; i++) await Task.Delay(100);
            var seen = Text(window, "DialogTitle");
            Expect(seen == wanted, seen == wanted ? what : $"{what} (se vio «{seen}»)");
        }
        async Task PressIn(Window from, string name)
        {
            var peer = new ButtonAutomationPeer((System.Windows.Controls.Button)from.FindName(name)!);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Clicked(300);
        }

        // "Haz 5 push-ups" opens the counter. Without a camera the alarm goes on.
        await Press("DoPushUps");
        var counter = Counter()!;
        Expect(counter is not null && !modal.IsVisible, "«Haz 5 push-ups» abre el contador");
        actions.Camera.Say(CameraState.NoCamera);
        await Task.Delay(1900);
        Expect(actions.Alarms == 1 && Text(counter!, "Guide") == "No encuentro ninguna cámara", "sin cámara la alarma sigue y lo explica");
        await Shot("8-sin-camara.png", counter);
        var first = actions.Camera;
        await PressIn(counter!, "Back");
        Expect(Counter() is null && first.Off && modal.IsVisible && actions.Alarms == 1, "volver apaga la cámara y la alarma sigue");

        await Press("DoPushUps");
        counter = Counter()!;
        var camera = actions.Camera;
        camera.Say(CameraState.Ready);
        await camera.See(200, 1000);
        Expect(actions.Alarms == 0 && camera.Card?.Title == "¡Prepárate!", "con persona delante se calla y hay cuenta atrás");
        await camera.See(200, 3600);
        Expect(actions.Alarms == 0 && Text(counter, "Guide") == "Baja", "pide bajar");
        await camera.See(330, 500);
        Save(counter, Path.Combine(directory, "9-contando.png"));
        Expect(Text(counter, "Guide") == "¡Sube!", "abajo pide subir");
        await camera.See(200, 700);
        Expect(Text(counter, "Counter") == "Push-ups: 1 / 5", "cuenta la primera");
        await Task.Delay(2000);
        Expect(actions.Alarms == 1, "si te vas, vuelve a sonar");
        await camera.See(200, 1200);
        for (var i = 0; i < 4; i++) await camera.PushUp();
        Expect(Text(counter, "Counter") == "Push-ups: 5 / 5" && camera.Card?.Title == "¡Listo!", "cinco terminan");
        Save(counter, Path.Combine(directory, "10-listo.png"));
        await Task.Delay(1900);
        Expect(Counter() is null && camera.Off && !modal.IsVisible && !modal.Ringing && actions.Alarms == 0,
            "las cinco flexiones apagan la alarma");

        await Click("TestAlarm");
        await Press("DoPushUps");
        await PressIn(Counter()!, "TestOff");
        Expect(Counter() is null && !modal.IsVisible && !modal.Ringing && actions.Alarms == 0,
            "«solo pruebas» también funciona desde el contador");

        // The rule for getting out, switched on only for this test, with 2 instead of 100.
        actions.StopReps = 2;
        await Click("Toggle");
        await ExpectTitle("2 push-ups para desactivar", "desactivar pide las flexiones");
        await Click("DialogOk");
        await PressIn(await OpenedCounter(), "Back");
        Expect(Counter() is null && headline.Text == "Estás protegido", "cancelar deja la protección");
        var before = words.Children.Count;
        var chip = (System.Windows.Controls.Button)((StackPanel)((Border)words.Children[0]).Child).Children[1];
        ((IInvokeProvider)new ButtonAutomationPeer(chip).GetPattern(PatternInterface.Invoke)).Invoke();
        await Clicked(300);
        await ExpectTitle("2 push-ups para quitar la palabra", "quitar una palabra las pide");
        await Click("DialogCancel");
        Expect(words.Children.Count == before, "sin hacerlas la palabra sigue");
        var adult = Find<System.Windows.Controls.CheckBox>("AdultList");
        ((IToggleProvider)new CheckBoxAutomationPeer(adult).GetPattern(PatternInterface.Toggle)).Toggle();
        adult.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Clicked(300);
        await Click("DialogCancel");
        Expect(adult.IsChecked == true, "quitar la lista de adultos también");
        await Click("Toggle");
        await Click("DialogOk");
        counter = await OpenedCounter();
        camera = actions.Camera;
        camera.Say(CameraState.Ready);
        await camera.See(200, 4600);
        Expect(actions.Alarms == 0, "este contador no tiene alarma");
        Expect(((System.Windows.Controls.Button)counter.FindName("TestOff")).Visibility == Visibility.Collapsed,
            "no hay botón para saltarse las flexiones");
        Save(counter, Path.Combine(directory, "11-para-desactivar.png"));
        for (var i = 0; i < 2; i++) await camera.PushUp();
        await Task.Delay(2000);
        Expect(Counter() is null && headline.Text == "Uli espera tu señal", "hechas las flexiones, desactiva");
        actions.StopReps = 0;
        await Click("Toggle");
        await Click("DialogOk");
        await Task.Delay(1500);
        Expect(headline.Text == "Estás protegido", "vuelve a activarse");

        await Task.Delay(1600);
        window.OnBlocked("sitio «reddit.com»");
        await Task.Delay(1200);
        Save(modal, Path.Combine(directory, "5-aviso.png"));
        Expect(!modal.Ringing && actions.Alarms == 0, "un sitio propio no hace sonar la alarma");

        await Click("TestAlarm");
        Expect(actions.Alarms == 1, "el botón Probar alarma la enciende");
        await Press("TestOff");
        Expect(actions.Alarms == 0, "y se puede apagar");

        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        await Shot("6-pequena.png");
        await Click("Toggle");
        await Task.Delay(700);
        Expect(headline.Text == "Uli espera tu señal", "desactiva");

        Expect(await ContactSheetAsync(Path.Combine(directory, "7-uli.png")) >= 15, "Uli hace todas sus gracias");

        File.WriteAllLines(Path.Combine(directory, "resultado.txt"), log);
        return passed;
    }

    /// <summary>One picture of Uli at the high point of every trick.</summary>
    private static async Task<int> ContactSheetAsync(string path)
    {
        var uli = new UliView { Width = 300, Height = 300, Idle = false };
        var stage = new Window
        {
            Width = 340,
            Height = 360,
            Content = new Grid { Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x14, 0x19, 0x36)), Children = { uli } },
            ShowActivated = false,
        };
        Hide(stage);
        stage.Show();
        await Task.Delay(500);

        var shots = new List<(string Name, BitmapSource Image)>();
        async Task Capture(string name)
        {
            var content = (FrameworkElement)stage.Content;
            var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(content);
            shots.Add((name, bitmap));
            await Task.CompletedTask;
        }

        await Capture("quieto");
        foreach (var (name, peak) in uli.Acts)
        {
            uli.Play(name);
            await Task.Delay(TimeSpan.FromSeconds(peak));
            await Capture(name);
            // Let the longest trick finish before the next one starts.
            await Task.Delay(TimeSpan.FromSeconds(3.6 - peak));
        }
        stage.Close();

        const int columns = 5, width = 260, height = 270;
        var rows = (shots.Count + columns - 1) / columns;
        var sheet = new DrawingVisual();
        using (var drawing = sheet.RenderOpen())
        {
            drawing.DrawRectangle(System.Windows.Media.Brushes.Black, null, new Rect(0, 0, columns * width, rows * height));
            for (var i = 0; i < shots.Count; i++)
            {
                var cell = new Rect(i % columns * width, i / columns * height, width - 4, height - 4);
                drawing.DrawImage(shots[i].Image, cell);
                drawing.DrawText(new FormattedText(shots[i].Name, System.Globalization.CultureInfo.InvariantCulture,
                    System.Windows.FlowDirection.LeftToRight, new Typeface("Segoe UI"), 15, System.Windows.Media.Brushes.White, 1),
                    new System.Windows.Point(cell.X + 8, cell.Y + cell.Height - 22));
            }
        }
        var output = new RenderTargetBitmap(columns * width, rows * height, 96, 96, PixelFormats.Pbgra32);
        output.Render(sheet);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(output));
        using var file = File.Create(path);
        encoder.Save(file);
        return shots.Count - 1;
    }

    private static void Save(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        var scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        var bitmap = new RenderTargetBitmap((int)(content.ActualWidth * scale), (int)(content.ActualHeight * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
