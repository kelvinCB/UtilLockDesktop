using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using UtilLock.Desktop.Core;

namespace UtilLock.Desktop.UI;

public partial class MainWindow : Window
{
    // Segoe glyphs: eye to reveal, crossed eye to hide again, small cross to remove.
    private const string EyeGlyph = "\uE7B3", HideGlyph = "\uED1A", RemoveGlyph = "\uE711";

    private readonly IAppActions _actions;
    private readonly AppConfig _config;
    private readonly bool _motion = SystemParameters.ClientAreaAnimation;
    private readonly HashSet<string> _shownWords = [], _shownSites = [];
    private IDisposable? _watcher;
    private BlockModal? _modal;
    private PushUpWindow? _earning;
    private TaskCompletionSource<bool>? _dialog;
    private bool _reveal, _busy, _exiting, _rendered;
    private bool? _pulsing;
    private (string Reason, DateTime At) _lastBlock;

    internal MainWindow(IAppActions actions)
    {
        _actions = actions;
        _config = actions.Load();
        InitializeComponent();

        AdultList.IsChecked = _config.BlockAdultList;
        FamilyDns.IsChecked = _config.FamilyDns;
        AdultList.Click += async (_, _) => await SwitchFilterAsync(AdultList, "quitar la lista de adultos",
            on => _config.BlockAdultList = on);
        FamilyDns.Click += async (_, _) => await SwitchFilterAsync(FamilyDns, "quitar el filtro DNS",
            on => _config.FamilyDns = on);
        Toggle.Click += async (_, _) => await (_config.Enabled ? DeactivateAsync() : ActivateAsync());
        Reapply.Click += async (_, _) => await ApplySystemAsync();
        Eye.Click += (_, _) => Reveal(!_reveal);
        AddWord.Click += (_, _) => SubmitWord();
        AddSite.Click += (_, _) => SubmitSite();
        WordInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) { SubmitWord(); e.Handled = true; } };
        SiteInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) { SubmitSite(); e.Handled = true; } };
        TestAlarm.Click += (_, _) => Modal.Ring("Prueba de la alarma",
            "Así suena cuando caes en una palabra prohibida.");
        DialogOk.Click += (_, _) => CloseDialog(true);
        DialogCancel.Click += (_, _) => CloseDialog(false);
        IsVisibleChanged += (_, _) => Animate();
        SourceInitialized += (_, _) => DarkTitleBar();
        Loaded += (_, _) => PlayEntrance();
        Hero.MouseMove += (_, e) => Uli.LookAt(e.GetPosition(Hero).X / Math.Max(1, Hero.ActualWidth) * 2 - 1);
        Hero.MouseLeave += (_, _) => Uli.LookAt(0);

        if (_config.Enabled) StartWatcher();
        RefreshView();
        _rendered = true;
    }

    // ---- state ----

    private void RefreshView()
    {
        var system = _actions.IsApplied();
        var on = _config.Enabled;
        var (pill, headline, detail, color) = (on, system) switch
        {
            (false, _) => ("PROTECCIÓN APAGADA", "Uli espera tu señal",
                "Actívala y los sitios y palabras de tu lista quedan fuera.", "#767CA0"),
            (true, true) => ("PROTECCIÓN ACTIVA", "Estás protegido",
                "Uli vigila tus navegadores y el sistema bloquea los sitios.", "#4CE0B3"),
            _ => ("PROTECCIÓN A MEDIAS", "Falta un paso",
                "Se vigilan los navegadores, pero falta el bloqueo del sistema.", "#FFC857"),
        };
        var brush = Brush(color);
        PillText.Text = pill;
        PillText.Foreground = brush;
        PillDot.Fill = brush;
        Pill.Background = new SolidColorBrush(brush.Color) { Opacity = 0.14 };
        Headline.Text = headline;
        Detail.Text = detail;
        Toggle.Content = on ? "Desactivar" : "Activar protección";
        Toggle.Style = (Style)FindResource(on ? "BaseButton" : "PrimaryButton");
        Toggle.FontSize = 17;
        Toggle.Padding = new Thickness(18, 15, 18, 15);
        Uli.Waiting = !on;
        Glow.Opacity = on ? 1 : 0.25;

        var stale = on && (!system || _actions.IsStale(_config));
        BannerText.Text = system
            ? "Cambiaste las listas. Aplícalas también al sistema."
            : "El bloqueo del sistema aún no está puesto.";
        if (stale && Banner.Visibility != Visibility.Visible) Appear(Banner, 0);
        Banner.Visibility = stale ? Visibility.Visible : Visibility.Collapsed;

        var rules = BlockRules.From(_config);
        SetNumber(StatSites, rules.Domains.Count);
        SetNumber(StatWords, rules.Keywords.Count);
        SetNumber(StatBlocks, _actions.BlocksToday);
        AdultHint.Text = $"{AdultDomains.All.Count} sitios ya incluidos.";
        SitesHint.Text = _config.Domains.Count == 0
            ? "Añade aquí cualquier sitio que quieras fuera."
            : "Incluye sus subdominios.";

        FillChips(Words, _config.Keywords, _shownWords, word => _reveal ? word : "••••••", RemoveWord,
            word => _reveal ? $"Quitar {word}" : "Quitar palabra oculta");
        FillChips(Sites, _config.Domains, _shownSites, site => site, RemoveSite, site => $"Quitar {site}");
        Animate();
    }

    private void FillChips(Panel panel, List<string> items, HashSet<string> shown, Func<string, string> label,
        Action<string> remove, Func<string, string> removeName)
    {
        panel.Children.Clear();
        var index = 0;
        foreach (var item in items.Order())
        {
            var close = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Content = RemoveGlyph,
                FontSize = 10,
                Width = 26,
                Height = 26,
                Background = System.Windows.Media.Brushes.Transparent,
                Margin = new Thickness(4, 0, 0, 0),
                ToolTip = "Quitar",
            };
            AutomationProperties.SetName(close, removeName(item));
            close.Click += (_, _) => remove(item);

            var content = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = label(item),
                FontSize = 13.5,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 300,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            content.Children.Add(close);

            var chip = new Border
            {
                Child = content,
                Background = (System.Windows.Media.Brush)FindResource("Chip"),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14, 3, 4, 3),
                Margin = new Thickness(0, 0, 8, 8),
            };
            panel.Children.Add(chip);
            // Only chips that were not there before pop in.
            if (!shown.Contains(item)) PopIn(chip, _rendered ? 0 : 0.35 + index * 0.05);
            index++;
        }
        shown.Clear();
        shown.UnionWith(items);
    }

    private void Changed()
    {
        _actions.Save(_config);
        if (_watcher is not null) _actions.UpdateWatcher(_watcher, BlockRules.From(_config));
        RefreshView();
    }

    private void SubmitWord()
    {
        var word = WordInput.Text.Trim().ToLowerInvariant();
        if (word.Length < Matcher.MinKeywordLength) { Shake(WordInput); return; }
        if (!_config.Keywords.Contains(word)) _config.Keywords.Add(word);
        WordInput.Clear();
        Changed();
    }

    private void SubmitSite()
    {
        if (SiteInput.Text.Trim().Length == 0) return;
        var domain = Matcher.NormalizeDomain(SiteInput.Text);
        if (domain is null)
        {
            SiteError.Text = "Escribe un sitio como ejemplo.com. Las palabras van en la lista de arriba.";
            SiteError.Visibility = Visibility.Visible;
            Shake(SiteInput);
            return;
        }
        SiteError.Visibility = Visibility.Collapsed;
        if (!_config.Domains.Contains(domain)) _config.Domains.Add(domain);
        SiteInput.Clear();
        Changed();
    }

    private async void RemoveWord(string word)
    {
        if (!await EarnAsync("quitar la palabra")) return;
        _config.Keywords.Remove(word);
        Changed();
    }

    private async void RemoveSite(string site)
    {
        if (!await EarnAsync("quitar el sitio")) return;
        _config.Domains.Remove(site);
        Changed();
    }

    /// <summary>Switching a filter on is free; switching it off weakens the protection.</summary>
    private async Task SwitchFilterAsync(System.Windows.Controls.CheckBox filter, string what, Action<bool> set)
    {
        var on = filter.IsChecked == true;
        if (!on && !await EarnAsync(what))
        {
            filter.IsChecked = true;
            return;
        }
        set(on);
        Changed();
    }

    /// <summary>
    /// Before anything that weakens an active protection: the push-ups, when that rule is switched
    /// on. True when the person may go ahead.
    /// </summary>
    private async Task<bool> EarnAsync(string what)
    {
        var reps = _actions.StopReps;
        if (!_config.Enabled || reps <= 0) return true;
        if (_earning is not null)
        {
            _earning.Activate();
            return false;
        }
        if (!await AskAsync($"{reps} push-ups para {what}",
                "La protección sigue activa hasta que las termines.", "Empezar", "Cancelar")) return false;

        var closed = new TaskCompletionSource<bool>();
        var counter = _earning = new PushUpWindow(_actions.CreateCamera(), reps, sound: null);
        counter.Closed += (_, _) =>
        {
            _earning = null;
            closed.SetResult(counter.Completed || counter.Skipped);
        };
        counter.Show();
        return await closed.Task;
    }

    private void Reveal(bool reveal)
    {
        _reveal = reveal;
        Eye.Content = reveal ? HideGlyph : EyeGlyph;
        var name = reveal ? "Ocultar las palabras" : "Ver las palabras";
        AutomationProperties.SetName(Eye, name);
        Eye.ToolTip = name;
        _shownWords.Clear();
        RefreshView();
    }

    // ---- activation ----

    private async Task ActivateAsync()
    {
        var ok = await AskAsync("¿Activamos la protección?",
            "•  Se cierran las pestañas (también las abiertas) con tus palabras o sitios.\n" +
            "•  Windows pedirá permiso de administrador para bloquear los sitios.\n" +
            (_config.FamilyDns ? "•  El DNS de tus redes pasará a Cloudflare 1.1.1.3.\n" : "") +
            "•  UtilLock arrancará al iniciar sesión.",
            "Activar", "Ahora no");
        if (!ok) return;

        _config.Enabled = true;
        _actions.Save(_config);
        _actions.SetAutostart(true);
        StartWatcher();
        await ApplySystemAsync();
        Celebrate();
    }

    private async Task DeactivateAsync()
    {
        if (_modal?.Ringing == true) return;
        if (!await EarnAsync("desactivar")) return;
        if (_actions.HasSystemChanges())
        {
            ShowBusy("Quitando el bloqueo", "Acepta el permiso de administrador de Windows.");
            var removed = await _actions.RemoveAsync();
            HideOverlay();
            if (!removed)
            {
                await TellAsync("Sigue activada", "No se pudo quitar el bloqueo del sistema.");
                RefreshView();
                return;
            }
        }
        _config.Enabled = false;
        _actions.Save(_config);
        _actions.SetAutostart(false);
        _watcher?.Dispose();
        _watcher = null;
        RefreshView();
    }

    private async Task ApplySystemAsync()
    {
        ShowBusy("Levantando el escudo", "Acepta el permiso de administrador de Windows.");
        var ok = await _actions.ApplyAsync();
        HideOverlay();
        RefreshView();
        if (!ok)
            await TellAsync("Falta el bloqueo del sistema",
                "Se canceló el permiso o hubo un error. La vigilancia de los navegadores sí está activa.");
    }

    private void StartWatcher()
    {
        _watcher?.Dispose();
        _watcher = _actions.StartWatcher(BlockRules.From(_config),
            reason => Dispatcher.BeginInvoke(() => OnBlocked(reason)));
    }

    internal void OnBlocked(string reason)
    {
        // The watcher retries while a tab refuses to close; count that once.
        var now = DateTime.UtcNow;
        if (_lastBlock.Reason == reason && now - _lastBlock.At < TimeSpan.FromSeconds(1.5)) return;
        _lastBlock = (reason, now);

        _actions.CountBlock();
        Uli.Guard();
        SetNumber(StatBlocks, _actions.BlocksToday);
        // The hidden word must not show up on the sign either.
        var shown = reason.StartsWith("palabra", StringComparison.Ordinal) ? "Palabra prohibida" : reason;
        if (AlarmRules.Rings(reason))
        {
            // The alarm needs the camera that the other counter may be using.
            _earning?.Close();
            Modal.Ring(shown, $"Haz {AlarmRules.Reps} push-ups para apagar la alarma y salir.");
        }
        else
            Modal.Announce(shown);
    }

    private BlockModal Modal => _modal ??= new BlockModal(_actions.StartAlarm, _actions.CreateCamera);

    // ---- dialogs ----

    private Task<bool> AskAsync(string title, string text, string accept, string? cancel)
    {
        _dialog?.TrySetResult(false);
        _dialog = new TaskCompletionSource<bool>();
        ShowOverlay(title, text, busy: false);
        DialogOk.Content = accept;
        DialogCancel.Content = cancel;
        DialogCancel.Visibility = cancel is null ? Visibility.Collapsed : Visibility.Visible;
        DialogOk.Focus();
        return _dialog.Task;
    }

    private Task<bool> TellAsync(string title, string text) => AskAsync(title, text, "Entendido", null);

    private void ShowBusy(string title, string text)
    {
        _busy = true;
        ShowOverlay(title, text, busy: true);
        var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever };
        SpinnerAngle.BeginAnimation(RotateTransform.AngleProperty, spin);
    }

    private void ShowOverlay(string title, string text, bool busy)
    {
        DialogTitle.Text = title;
        DialogText.Text = text;
        DialogText.TextAlignment = text.StartsWith('•') ? TextAlignment.Left : TextAlignment.Center;
        Spinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        DialogButtons.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        // Keeps the keyboard from reaching the page behind the dialog.
        Page.IsEnabled = false;
        Overlay.Visibility = Visibility.Visible;
        Overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Time(0.2)));
        var pop = new DoubleAnimation(0.88, 1, Time(0.3)) { EasingFunction = new BackEase { Amplitude = 0.35 } };
        DialogScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        DialogScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }

    private void CloseDialog(bool result)
    {
        if (_busy) return;
        HideOverlay();
        _dialog?.TrySetResult(result);
    }

    private void HideOverlay()
    {
        _busy = false;
        SpinnerAngle.BeginAnimation(RotateTransform.AngleProperty, null);
        Overlay.Visibility = Visibility.Collapsed;
        Page.IsEnabled = true;
    }

    // ---- motion ----

    private Duration Time(double seconds) => TimeSpan.FromSeconds(_motion ? seconds : 0);

    private static SolidColorBrush Brush(string color) =>
        new((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color));

    /// <summary>Loops only while they can be seen.</summary>
    private void Animate()
    {
        var active = _motion && IsVisible && _config.Enabled;
        if (_pulsing == active) return;
        _pulsing = active;

        var rings = new[] { Ring1, Ring2, Ring3 };
        for (var i = 0; i < rings.Length; i++)
        {
            var scale = new ScaleTransform(1, 1);
            rings[i].RenderTransform = scale;
            rings[i].BeginAnimation(OpacityProperty, null);
            if (!active) continue;
            var grow = Loop(new DoubleAnimation(0.72, 1.45, TimeSpan.FromSeconds(3)) { BeginTime = TimeSpan.FromSeconds(i) });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            rings[i].BeginAnimation(OpacityProperty,
                Loop(new DoubleAnimation(0.7, 0, TimeSpan.FromSeconds(3)) { BeginTime = TimeSpan.FromSeconds(i) }));
        }

        Glow.BeginAnimation(WidthProperty, active
            ? Loop(new DoubleAnimation(280, 318, TimeSpan.FromSeconds(2.4)) { AutoReverse = true })
            : null);
    }

    private static DoubleAnimation Loop(DoubleAnimation animation)
    {
        animation.RepeatBehavior = RepeatBehavior.Forever;
        Timeline.SetDesiredFrameRate(animation, 30);
        return animation;
    }

    private void Celebrate()
    {
        if (!_motion || !_actions.IsApplied()) return;
        Uli.Celebrate();
    }

    private void PlayEntrance()
    {
        Appear(Hero, 0);
        var delay = 0.08;
        foreach (UIElement card in Cards.Children)
        {
            if (card == Banner) continue;
            Appear(card, delay);
            delay += 0.08;
        }
    }

    /// <summary>Fade and rise into place.</summary>
    private void Appear(UIElement element, double delay)
    {
        if (!_motion) return;
        var shift = new TranslateTransform(0, 18);
        element.RenderTransform = shift;
        var begin = TimeSpan.FromSeconds(delay);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        element.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(begin)),
                new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(begin + TimeSpan.FromSeconds(0.35))),
            },
            FillBehavior = FillBehavior.Stop,
        });
        shift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(18, 0, TimeSpan.FromSeconds(0.45)) { BeginTime = begin, EasingFunction = ease });
    }

    private void PopIn(FrameworkElement element, double delay)
    {
        if (!_motion) return;
        var scale = new ScaleTransform(0.4, 0.4);
        element.RenderTransform = scale;
        element.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        var grow = new DoubleAnimation(0.4, 1, TimeSpan.FromSeconds(0.35))
        {
            BeginTime = TimeSpan.FromSeconds(delay),
            EasingFunction = new BackEase { Amplitude = 0.6 },
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    private void Shake(UIElement element)
    {
        if (!_motion) return;
        var shift = new TranslateTransform();
        element.RenderTransform = shift;
        var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(0.35) };
        double[] offsets = [-9, 8, -6, 4, 0];
        for (var i = 0; i < offsets.Length; i++)
            shake.KeyFrames.Add(new LinearDoubleKeyFrame(offsets[i], KeyTime.FromPercent((i + 1.0) / offsets.Length)));
        shift.BeginAnimation(TranslateTransform.XProperty, shake);
    }

    /// <summary>Counts up to the new value.</summary>
    private void SetNumber(TextBlock block, int target)
    {
        var current = int.TryParse(block.Text, out var value) ? value : 0;
        if (block.Tag is DispatcherTimer running) running.Stop();
        if (!_motion || current == target) { block.Text = target.ToString(); return; }
        var steps = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) =>
        {
            steps++;
            block.Text = ((int)Math.Round(current + (target - current) * Math.Min(1, steps / 18.0))).ToString();
            if (steps >= 18) timer.Stop();
        };
        block.Tag = timer;
        timer.Start();
    }

    // ---- window ----

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    private void DarkTitleBar()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var dark = 1;
        DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        var caption = 0x001C0D0A; // #0A0D1C as 0x00BBGGRR
        DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
    }

    public void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        Reveal(false);
    }

    public async Task QuitAsync()
    {
        if (_modal?.Ringing == true) return;
        if (_config.Enabled)
        {
            ShowFromTray();
            if (_busy) return;
            if (_actions.StopReps > 0)
            {
                if (!await EarnAsync("salir")) return;
            }
            else if (!await AskAsync("¿Salir de UtilLock?",
                         "Las palabras dejan de vigilarse hasta que vuelvas a abrirlo.", "Salir", "Quedarme"))
                return;
        }
        _exiting = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // While active, closing the window only hides it.
        if (!_exiting && _config.Enabled)
        {
            e.Cancel = true;
            Reveal(false);
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _watcher?.Dispose();
        _earning?.Close();
        _modal?.Silence();
        _modal?.Close();
        base.OnClosed(e);
        System.Windows.Application.Current.Shutdown();
    }
}
