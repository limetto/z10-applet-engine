using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Z10.App;

/// <summary>
/// Hält das Symbol im Infobereich am Leben. Es verschwindet sonst in zwei Fällen:
/// <list type="bullet">
/// <item>Der Explorer startet neu (Absturz, Update, Wechsel von Bildschirm oder DPI …). Windows meldet das allen
/// Fenstern mit „TaskbarCreated“ – aber nicht an Programme mit Administratorrechten, weil die Meldung vom Explorer
/// mit niedrigeren Rechten kommt (UIPI). Diese App läuft als Administrator, die Meldung kam also nie an.</item>
/// <item>Beim Autostart läuft die App schon, bevor es die Taskleiste gibt; das Symbol wird dann nie angelegt.</item>
/// </list>
/// Abhilfe: ein unsichtbares Fenster, das „TaskbarCreated“ ausdrücklich zulässt, und zusätzlich alle paar Sekunden
/// ein Blick, ob die Taskleiste neu ist. In beiden Fällen wird das Symbol neu angemeldet.
/// </summary>
internal sealed class TrayGuard : IDisposable
{
    private const uint MsgfltAllow = 1;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr changeInfo);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    private readonly Action _readd;
    private readonly uint _taskbarCreated;
    private readonly HwndSource _window;
    private readonly DispatcherTimer _timer;
    private IntPtr _taskbar;

    public TrayGuard(Action readd)
    {
        _readd = readd;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        // unsichtbares Fenster oberster Ebene (Nachrichten-Fenster bekommen keine Rundrufe)
        _window = new HwndSource(new HwndSourceParameters("Z10 Applet Engine – Tray") { Width = 0, Height = 0, WindowStyle = 0 });
        try { ChangeWindowMessageFilterEx(_window.Handle, _taskbarCreated, MsgfltAllow, IntPtr.Zero); } catch (EntryPointNotFoundException) { }
        _window.AddHook(WndProc);

        _taskbar = FindWindow("Shell_TrayWnd", null);
        // ohne Taskleiste (früher Autostart) öfter nachsehen, danach gelegentlich
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_taskbar == IntPtr.Zero ? 2 : 10) };
        _timer.Tick += (_, _) => Check();
        _timer.Start();
    }

    private void Check()
    {
        var now = FindWindow("Shell_TrayWnd", null);
        if (now != IntPtr.Zero && now != _taskbar)
        {
            _taskbar = now;
            _timer.Interval = TimeSpan.FromSeconds(10);
            _readd();
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if ((uint)msg == _taskbarCreated && _taskbarCreated != 0)
        {
            _taskbar = FindWindow("Shell_TrayWnd", null);
            _readd();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        _timer.Stop();
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }
}
