using Forms = System.Windows.Forms;

namespace UtilLock.Desktop.UI;

/// <summary>Icon next to the clock. WPF has none of its own, so this one comes from Windows Forms.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayIcon(MainWindow window)
    {
        var resource = System.Windows.Application.GetResourceStream(
            new Uri("pack://application:,,,/UtilLockDesktop;component/Assets/utillock.ico"))!;
        using var stream = resource.Stream;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Abrir UtilLock", null, (_, _) => window.ShowFromTray());
        menu.Items.Add("Salir", null, async (_, _) => await window.QuitAsync());
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "UtilLock",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => window.ShowFromTray();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
