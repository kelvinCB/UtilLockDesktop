using System.Diagnostics;
using System.Windows.Automation;
using UtilLock.Desktop.Core;

namespace UtilLock.Desktop.Watch;

/// <summary>
/// Reads the address bar of every visible browser window through Windows UI Automation and closes
/// the tab when it matches a rule. This is the desktop equivalent of an accessibility service.
/// </summary>
public sealed class BrowserWatcher : IDisposable
{
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "brave", "firefox", "opera", "vivaldi", "chromium", "iexplore",
        "librewolf", "waterfox", "floorp", "zen", "browser", "arc", "thorium", "tor",
    };

    private sealed class WindowState
    {
        public AutomationElement? AddressBar;
        public DateTime NextLookup;
        public DateTime NextAction;
        public int Attempts;
    }

    private readonly Dictionary<nint, WindowState> _windows = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _thread;
    private volatile BlockRules _rules;

    public event Action<string>? Blocked;
    public event Action<string>? Error;

    public BrowserWatcher(BlockRules rules)
    {
        _rules = rules;
        _thread = new Thread(Loop) { IsBackground = true, Name = "UtilLock watcher" };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    public void Update(BlockRules rules) => _rules = rules;

    public void Start() => _thread.Start();

    public void Dispose()
    {
        _stop.Cancel();
        if (_thread.IsAlive) _thread.Join(TimeSpan.FromSeconds(3));
    }

    private void Loop()
    {
        while (!_stop.IsCancellationRequested)
        {
            try { Scan(); }
            catch (Exception ex) { Error?.Invoke(ex.Message); }
            _stop.Token.WaitHandle.WaitOne(300);
        }
    }

    private void Scan()
    {
        var alive = new HashSet<nint>();
        var names = new Dictionary<uint, string>();
        foreach (var (window, processId) in Native.VisibleWindows())
        {
            if (!names.TryGetValue(processId, out var name)) names[processId] = name = ProcessName(processId);
            if (!Browsers.Contains(name)) continue;
            alive.Add(window);
            try { Inspect(window); }
            catch (ElementNotAvailableException) { _windows.Remove(window); }
            catch (Exception ex) { Error?.Invoke(ex.Message); }
        }
        foreach (var gone in _windows.Keys.Where(k => !alive.Contains(k)).ToList()) _windows.Remove(gone);
    }

    private static string ProcessName(uint processId)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch (ArgumentException) { return ""; }
    }

    private void Inspect(nint window)
    {
        var title = Native.Title(window);
        if (title.Length == 0) return;
        if (!_windows.TryGetValue(window, out var state)) _windows[window] = state = new WindowState();

        if (state.AddressBar is null && DateTime.UtcNow >= state.NextLookup)
        {
            state.AddressBar = FindAddressBar(AutomationElement.FromHandle(window));
            state.NextLookup = DateTime.UtcNow.AddSeconds(2);
        }

        var rules = _rules;
        string? reason;
        if (state.AddressBar is { } bar && TryRead(bar, out var address, out var typing))
        {
            // While the user is typing, the bar is not a page yet.
            if (typing) return;
            reason = address.Length > 0 ? Matcher.CheckAddress(address, rules) : Matcher.CheckTitle(title, rules);
        }
        else
        {
            state.AddressBar = null;
            reason = Matcher.CheckTitle(title, rules);
        }

        if (reason is null)
        {
            state.Attempts = 0;
            return;
        }
        Act(window, state, reason);
    }

    private void Act(nint window, WindowState state, string reason)
    {
        if (DateTime.UtcNow < state.NextAction) return;
        state.NextAction = DateTime.UtcNow.AddMilliseconds(900);
        state.Attempts++;

        if (Native.GetForegroundWindow() != window) Native.SetForegroundWindow(window);
        // If the tab cannot be closed (focus denied, shortcut ignored), hide the whole window.
        if (state.Attempts > 2 || !Native.CloseTab(window)) Native.Minimize(window);
        Blocked?.Invoke(reason);
    }

    private static bool TryRead(AutomationElement bar, out string address, out bool typing)
    {
        address = "";
        typing = false;
        try
        {
            if (!bar.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern)) return false;
            address = ((ValuePattern)pattern).Current.Value;
            typing = bar.Current.HasKeyboardFocus;
            return true;
        }
        catch (ElementNotAvailableException) { return false; }
    }

    private static AutomationElement? FindAddressBar(AutomationElement root)
    {
        // Chrome and Edge, Brave, Opera, and the Firefox family.
        var known = new OrCondition(
            new PropertyCondition(AutomationElement.ClassNameProperty, "OmniboxViewViews"),
            new PropertyCondition(AutomationElement.ClassNameProperty, "BraveOmniboxViewViews"),
            new PropertyCondition(AutomationElement.ClassNameProperty, "AddressTextfieldView"),
            new PropertyCondition(AutomationElement.AutomationIdProperty, "urlbar-input"));
        var found = root.FindFirst(TreeScope.Descendants, known);
        if (found is not null) return found;

        // Other browsers: only a text box that lives in a toolbar, never one inside the page.
        var toolbars = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ToolBar));
        var edit = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit);
        foreach (AutomationElement toolbar in toolbars)
        {
            found = toolbar.FindFirst(TreeScope.Descendants, edit);
            if (found is not null) return found;
        }
        return null;
    }
}
