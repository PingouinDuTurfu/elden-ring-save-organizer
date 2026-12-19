using System.Drawing;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace EldenRingSaveOrganizer.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private AppController? _controller;
    private MainWindow? _window;
    private WinForms.NotifyIcon? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, "EldenRingSaveOrganizer.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            MessageBox.Show("Elden Ring Save Organizer est déjà lancé (icône près de l'horloge).", "Déjà lancé");
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "Erreur inattendue", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        _controller = new AppController();
        _window = new MainWindow(_controller, ExitApp);
        _controller.ToggleWindowRequested += ToggleWindow;
        _controller.Notified += ShowNotification;

        CreateTray();

        if (_controller.Settings.StartMinimized && _controller.ConfigurationError == null)
            _tray!.ShowBalloonTip(3000, "Elden Ring Save Organizer", "Lancé en arrière-plan. Les raccourcis sont actifs.", WinForms.ToolTipIcon.Info);
        else
            _window.Show();
    }

    private void CreateTray()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Ouvrir", null, (_, _) => ShowWindow());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Sauvegarder maintenant", null, (_, _) => _ = _controller!.SaveNowAsync());
        menu.Items.Add("Recharger la dernière save", null, (_, _) => _ = _controller!.ReloadAsync());
        menu.Items.Add("Reprendre la partie principale", null, (_, _) => _ = _controller!.RestoreMainRunAsync());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Quitter", null, (_, _) => ExitApp());

        _tray = new WinForms.NotifyIcon
        {
            Icon = AppIcon.Create(),
            Text = "Elden Ring Save Organizer",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => ShowWindow();
    }

    private void ShowNotification(string title, string message, bool isError)
    {
        _window?.ShowMessage(title, message, isError);
        if (_controller?.Settings.ShowNotifications == true)
            _tray?.ShowBalloonTip(4000, title, message, isError ? WinForms.ToolTipIcon.Error : WinForms.ToolTipIcon.Info);
    }

    private void ShowWindow()
    {
        if (_window == null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void ToggleWindow()
    {
        if (_window == null) return;
        if (_window.IsVisible && _window.WindowState != WindowState.Minimized) _window.Hide();
        else ShowWindow();
    }

    private void ExitApp()
    {
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _controller?.Dispose();
        _window?.CloseForReal();
        _singleInstance?.ReleaseMutex();
        Shutdown();
    }
}

/// <summary>Icône dessinée au lancement (pas de fichier image à fournir).</summary>
internal static class AppIcon
{
    public static Icon Create()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var gold = new SolidBrush(Color.FromArgb(214, 175, 92));
            using var dark = new SolidBrush(Color.FromArgb(30, 26, 20));
            g.FillEllipse(dark, 1, 1, 30, 30);
            g.FillEllipse(gold, 4, 4, 24, 24);
            g.FillEllipse(dark, 8, 8, 16, 16);
            g.FillRectangle(gold, 15, 2, 2, 28);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
