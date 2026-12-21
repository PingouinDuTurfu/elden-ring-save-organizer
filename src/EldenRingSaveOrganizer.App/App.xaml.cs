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

        string? settingsPath = ArgValue(e.Args, "--settings");
        string? screenshot = ArgValue(e.Args, "--screenshot");
        string? screenshotSettings = ArgValue(e.Args, "--screenshot-settings");
        string? screenshotRuns = ArgValue(e.Args, "--screenshot-runs");
        bool devRun = settingsPath != null;

        // Un profil séparé (--settings) peut tourner à côté de l'instance normale.
        _singleInstance = new Mutex(true, devRun ? "EldenRingSaveOrganizer.Dev." + settingsPath!.GetHashCode() : "EldenRingSaveOrganizer.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            ThemedDialog.Info(null, "Déjà lancé", "Elden Ring Save Organizer tourne déjà : son icône est près de l'horloge.");
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            ThemedDialog.Info(_window, "Erreur inattendue", args.Exception.Message, DialogKind.Danger);
            args.Handled = true;
        };

        _controller = new AppController(settingsPath);
        _window = new MainWindow(_controller, ExitApp);
        _controller.ToggleWindowRequested += ToggleWindow;
        _controller.Notified += ShowNotification;

        if (screenshot != null || screenshotSettings != null || screenshotRuns != null)
        {
            Screenshots.Run(_window, screenshot, screenshotSettings, screenshotRuns, _controller, ExitApp);
            return;
        }

        CreateTray();

        if (_controller.Settings.StartMinimized && _controller.ConfigurationError == null)
            _tray!.ShowBalloonTip(3000, "Elden Ring Save Organizer", "Lancé en arrière-plan. Les raccourcis sont actifs.", WinForms.ToolTipIcon.Info);
        else
            _window.Show();
    }

    private static string? ArgValue(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private void CreateTray()
    {
        var menu = new WinForms.ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            BackColor = DarkMenuRenderer.Back,
            ForeColor = DarkMenuRenderer.Fore,
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9.5f),
            Padding = new WinForms.Padding(4),
        };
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

/// <summary>Menu de l'icône de notification aux couleurs du logiciel.</summary>
internal sealed class DarkMenuRenderer() : WinForms.ToolStripProfessionalRenderer(new DarkColors())
{
    public static readonly Color Back = Color.FromArgb(0x22, 0x1F, 0x18);
    public static readonly Color Fore = Color.FromArgb(0xEC, 0xE6, 0xD8);
    private static readonly Color Hover = Color.FromArgb(0x33, 0x2E, 0x24);

    protected override void OnRenderItemText(WinForms.ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = Fore;
        base.OnRenderItemText(e);
    }

    private sealed class DarkColors : WinForms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Back;
        public override Color MenuBorder => Hover;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color ImageMarginGradientBegin => Back;
        public override Color ImageMarginGradientMiddle => Back;
        public override Color ImageMarginGradientEnd => Back;
        public override Color SeparatorDark => Hover;
        public override Color SeparatorLight => Back;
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
