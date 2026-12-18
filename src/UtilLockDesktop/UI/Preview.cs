using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UtilLock.Desktop.Core;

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

        private sealed class Released(Action release) : IDisposable
        {
            public void Dispose() => release();
        }

        private sealed class Nothing : IDisposable
        {
            public void Dispose() { }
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
            await Task.Delay(250);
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
            await Task.Delay(300);
        }
        await Press("DoPushUps");
        Expect(modal.Ringing && ((TextBlock)modal.FindName("CameraNote")!).Visibility == Visibility.Visible,
            "sin cámara la alarma sigue y lo explica");
        modal.Close();
        await Click("Toggle");
        Expect(modal.IsVisible && modal.Ringing && headline.Text == "Estás protegido", "con la alarma no se cierra ni se desactiva");
        await Press("TestOff");
        Expect(!modal.IsVisible && actions.Alarms == 0, "el botón de pruebas la apaga");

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
