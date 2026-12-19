using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace EldenRingSaveOrganizer.App;

/// <summary>Barre de titre Windows sombre et teintée (Windows 11 ; ignoré ailleurs).</summary>
public static class WindowTheme
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void Apply(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            Set(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
            Set(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, 2); // arrondi
            Set(hwnd, DWMWA_CAPTION_COLOR, Rgb(0x0F, 0x0E, 0x0C));
            Set(hwnd, DWMWA_BORDER_COLOR, Rgb(0x33, 0x2E, 0x24));
            Set(hwnd, DWMWA_TEXT_COLOR, Rgb(0xEC, 0xE6, 0xD8));
        };
    }

    private static int Rgb(byte r, byte g, byte b) => r | (g << 8) | (b << 16);

    private static void Set(IntPtr hwnd, int attr, int value)
    {
        try { DwmSetWindowAttribute(hwnd, attr, ref value, sizeof(int)); } catch { }
    }
}
