using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EldenRingSaveOrganizer.App;

/// <summary>
/// Outil de développement : <c>--screenshot fichier.png</c> et <c>--screenshot-settings fichier.png</c>
/// enregistrent une capture des fenêtres puis quittent (utilisé pour vérifier le rendu).
/// </summary>
internal static class Screenshots
{
    public static void Run(MainWindow main, string? mainPath, string? settingsPath, string? runsPath, AppController controller, Action exit)
    {
        main.Show();
        Later(main, () =>
        {
            if (mainPath != null)
            {
                main.SelectFirstSave();
                Later(main, () =>
                {
                    Capture((FrameworkElement)main.Content, mainPath);
                    Runs();
                });
            }
            else Runs();
        });

        void Runs()
        {
            if (runsPath == null) { Next(); return; }
            var menu = main.OpenRunMenu();
            Later(main, () =>
            {
                if (menu != null)
                {
                    Capture(menu, runsPath);
                    menu.IsOpen = false;
                }
                Next();
            });
        }

        void Next()
        {
            if (settingsPath == null) { exit(); return; }
            var settings = new SettingsWindow(controller.Settings) { Owner = main };
            settings.ContentRendered += (_, _) => Later(settings, () =>
            {
                Capture((FrameworkElement)settings.Content, settingsPath);
                settings.Close();
                exit();
            });
            settings.Show();
        }
    }

    private static void Later(Window w, Action action)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        t.Tick += (_, _) => { t.Stop(); action(); };
        t.Start();
    }

    private static void Capture(FrameworkElement element, string path)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        int w = (int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX);
        int h = (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY);
        var bmp = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen())
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0F, 0x0E, 0x0C)), null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        bmp.Render(bg);
        bmp.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
