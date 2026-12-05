using static Z10.Core.Localization.Loc;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Z10.Core.Device;

/// <summary>
/// Tastenereignisse. Die Tastatur meldet Tasten als Input-Report 9 auf der Vendor-Collection (Usage Page 0xFF00):
///   09 E2 &lt;Zeile&gt; &lt;Spalte&gt; 03 &lt;1 = gedrückt, 0 = losgelassen&gt; 00 00 00
/// Zeile × 8 + Spalte ist die Matrixposition – dieselbe Nummerierung wie in der Beleuchtungsmaske
/// (E6 = 0F/05 = 125, E7 = 0F/07 = 127). Die Firmware meldet so nicht nur E-Tasten, sondern auch normale Tasten
/// (z. B. Pfeil rechts = 0C/05) – deshalb muss die Zeile mit ausgewertet werden.
/// </summary>
public static class Z10Keys
{
    public const ushort EventUsagePage = 0xFF00;

    /// <summary>Matrixpositionen der E-Tasten.</summary>
    public const byte E6 = 125;
    public const byte E7 = 127;

    /// <param name="Code">Matrixposition (Zeile × 8 + Spalte).</param>
    public readonly record struct KeyEvent(byte Code, bool Pressed)
    {
        public string Name => KeyName(Code);
        public bool IsEKey => Array.IndexOf(Z10KeyLayout.EKeyPositions, (int)Code) >= 0;
    }

    public static string KeyName(byte code)
    {
        int e = Array.IndexOf(Z10KeyLayout.EKeyPositions, (int)code);
        return e >= 0 ? $"E{e + 1}" : L("Taste Pos. {0}", code);
    }

    /// <summary>
    /// Meldung der Tastatur, dass das Profil gewechselt wurde (z. B. an der Tastatur selbst): 09 00 01 00 &lt;P&gt;.
    /// Aus dem Code von EVGA Unleash (hid.exe); null = keine Profilmeldung.
    /// </summary>
    public static int? ParseProfileChange(ReadOnlySpan<byte> report)
    {
        if (report.Length < 5 || report[0] != 0x09 || report[1] != 0x00 || report[2] != 0x01 || report[3] != 0x00) return null;
        return report[4] is >= 1 and <= 5 ? report[4] : null;
    }

    /// <summary>Wertet einen Input-Report aus (inkl. Report-ID im ersten Byte). null = kein Tastenereignis.</summary>
    public static KeyEvent? Parse(ReadOnlySpan<byte> report)
    {
        if (report.Length < 6 || report[0] != 0x09 || report[1] != 0xE2 || report[4] != 0x03) return null;
        if (report[2] > 15 || report[3] > 7) return null;
        return new KeyEvent((byte)(report[2] * 8 + report[3]), report[5] == 1);
    }
}

/// <summary>
/// Liest Tastenereignisse der Z10 in einem eigenen Thread. Verbindet sich bei Bedarf neu
/// (Abstecken, Ruhezustand). Keine Tastatur-Hooks, kein Treiber nötig.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Z10KeyListener : IDisposable
{
    private readonly Thread _thread;
    private volatile bool _running = true;
    private volatile SafeFileHandle? _handle;

    /// <summary>Wird im Lese-Thread ausgelöst.</summary>
    public event Action<Z10Keys.KeyEvent>? KeyEvent;

    /// <summary>Die Tastatur meldet ein neues aktives Profil (1..5). Im Lese-Thread.</summary>
    public event Action<int>? ProfileChanged;

    public bool IsConnected => _handle is { IsInvalid: false, IsClosed: false };

    public Z10KeyListener()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Z10 Tasten", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Loop()
    {
        while (_running)
        {
            var (handle, length) = Z10HidDevice.OpenCollection(Z10Keys.EventUsagePage, minInputLength: 9);
            if (handle is null)
            {
                Sleep(3000);
                continue;
            }
            _handle = handle;
            var buffer = new byte[Math.Max(9, length)];
            try
            {
                while (_running)
                {
                    if (!ReadFile(handle, buffer, buffer.Length, out int read, IntPtr.Zero) || read <= 0) break;
                    if (Z10Keys.Parse(buffer.AsSpan(0, read)) is Z10Keys.KeyEvent ev)
                    {
                        try { KeyEvent?.Invoke(ev); } catch (Exception) { }
                    }
                    else if (Z10Keys.ParseProfileChange(buffer.AsSpan(0, read)) is int profile)
                    {
                        try { ProfileChanged?.Invoke(profile); } catch (Exception) { }
                    }
                }
            }
            finally
            {
                _handle = null;
                handle.Dispose();
            }
            Sleep(1000);
        }
    }

    private void Sleep(int ms)
    {
        for (int i = 0; i < ms / 100 && _running; i++) Thread.Sleep(100);
    }

    public void Dispose()
    {
        _running = false;
        var h = _handle;
        if (h is not null && !h.IsClosed) CancelIoEx(h, IntPtr.Zero);   // blockierendes ReadFile beenden
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(SafeFileHandle file, byte[] buffer, int toRead, out int read, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);
}
