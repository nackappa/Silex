using System.Windows;
using Forms = System.Windows.Forms;

namespace Notchify.App.Platform;

/// <summary>Notification-area icon: quick actions, quit, and Windows notifications.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripMenuItem _pinItem;

    public TrayIcon(Action togglePanel, Action quickNote, Action<bool> setPinned, Func<bool> isPinned, Action openSettings, Action quit)
    {
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/notchify.ico"))?.Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = stream is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(stream),
            Text = "Notchify",
            Visible = true,
        };

        var menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
        menu.Items.Add("Abrir painel", null, (_, _) => togglePanel());
        menu.Items.Add("Nova nota rápida", null, (_, _) => quickNote());
        _pinItem = new Forms.ToolStripMenuItem("Manter painel aberto") { CheckOnClick = true };
        _pinItem.Click += (_, _) => setPinned(_pinItem.Checked);
        menu.Items.Add(_pinItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Configurações…", null, (_, _) => openSettings());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Sair do Notchify", null, (_, _) => quit());
        menu.Opening += (_, _) => _pinItem.Checked = isPinned();
        _icon.ContextMenuStrip = menu;
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) togglePanel();
        };
    }

    /// <summary>Shows a standard Windows notification (toast on Windows 10/11).</summary>
    public void Notify(string title, string message)
    {
        try
        {
            _icon.ShowBalloonTip(5000, title, message, Forms.ToolTipIcon.None);
        }
        catch
        {
            // Notifications may be disabled by the user; nothing else to do.
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
