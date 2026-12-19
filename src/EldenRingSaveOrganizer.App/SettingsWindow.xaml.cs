using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EldenRingSaveOrganizer.Core;
using Microsoft.Win32;

namespace EldenRingSaveOrganizer.App;

public partial class SettingsWindow : Window
{
    private readonly OrganizerSettings _original;
    private List<HotkeyRow> _rows = [];

    public OrganizerSettings Result { get; private set; } = new();

    public SettingsWindow(OrganizerSettings settings)
    {
        InitializeComponent();
        WindowTheme.Apply(this);
        _original = settings;
        SavePathBox.Text = settings.SaveFilePath;
        LibraryPathBox.Text = settings.LibraryPath;
        SoundsCheck.IsChecked = settings.PlaySounds;
        NotificationsCheck.IsChecked = settings.ShowNotifications;
        MinimizedCheck.IsChecked = settings.StartMinimized;
        MaxPracticeBox.Text = settings.MaxPracticeBackups.ToString();
        SetRows(settings.Hotkeys);
    }

    private void SetRows(IEnumerable<HotkeyBinding> bindings)
    {
        _rows = bindings.Select(b => new HotkeyRow(new HotkeyBinding { Action = b.Action, Modifiers = b.Modifiers, VirtualKey = b.VirtualKey })).ToList();
        HotkeyList.ItemsSource = _rows;
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        if (sender is not TextBox { Tag: HotkeyRow row }) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) { MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); return; }
        if (HotkeyText.IsModifierKey(key)) return; // on attend la touche principale
        row.Set(HotkeyText.FromWpf(Keyboard.Modifiers), KeyInterop.VirtualKeyFromKey(key));
    }

    private void HotkeyBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { Tag: HotkeyRow row }) row.Capturing = true;
    }

    private void HotkeyBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { Tag: HotkeyRow row }) row.Capturing = false;
    }

    private void ClearHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: HotkeyRow row }) row.Set(HotkeyModifiers.None, 0);
    }

    private void DefaultHotkeys_Click(object sender, RoutedEventArgs e) => SetRows(OrganizerSettings.DefaultHotkeys());

    private void DetectSave_Click(object sender, RoutedEventArgs e)
    {
        var path = LiveSaveFile.FindDefaultPath();
        if (path != null) SavePathBox.Text = path;
        else ShowError("Aucune save trouvée dans %APPDATA%\\EldenRing.");
    }

    private void BrowseSave_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Fichier de save d'Elden Ring",
            Filter = "Save Elden Ring (ER0000.sl2)|*.sl2|Tous les fichiers|*.*",
            InitialDirectory = File.Exists(SavePathBox.Text)
                ? Path.GetDirectoryName(SavePathBox.Text)
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EldenRing"),
        };
        if (dialog.ShowDialog(this) == true) SavePathBox.Text = dialog.FileName;
    }

    private void BrowseLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Dossier de la bibliothèque de saves" };
        if (Directory.Exists(LibraryPathBox.Text)) dialog.InitialDirectory = LibraryPathBox.Text;
        if (dialog.ShowDialog(this) == true) LibraryPathBox.Text = dialog.FolderName;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(MaxPracticeBox.Text.Trim(), out int max) || max < 0)
        {
            ShowError("Le nombre de copies d'entraînement doit être un nombre ≥ 0.");
            return;
        }
        string savePath = SavePathBox.Text.Trim();
        if (!File.Exists(savePath))
        {
            ShowError("Le fichier de save indiqué n'existe pas.");
            return;
        }
        var validation = Sl2Validator.Validate(File.ReadAllBytes(savePath));
        if (!validation.IsValid)
        {
            ShowError("Ce fichier ne ressemble pas à une save Elden Ring valide : " + validation.Error);
            return;
        }

        var result = new OrganizerSettings
        {
            SaveFilePath = savePath,
            LibraryPath = string.IsNullOrWhiteSpace(LibraryPathBox.Text) ? OrganizerSettings.DefaultLibraryPath : LibraryPathBox.Text.Trim(),
            Hotkeys = _rows.Select(r => r.Binding).ToList(),
            PlaySounds = SoundsCheck.IsChecked == true,
            ShowNotifications = NotificationsCheck.IsChecked == true,
            StartMinimized = MinimizedCheck.IsChecked == true,
            MaxPracticeBackups = max,
        };
        var conflicts = result.FindConflicts().ToList();
        if (conflicts.Count > 0)
        {
            ShowError("Même raccourci pour plusieurs actions : " + string.Join(" ; ", conflicts));
            return;
        }
        if (max > 0 && _original.MaxPracticeBackups == 0 &&
            !ThemedDialog.Confirm(this, "Limiter les copies auto ?",
                $"Les copies auto d'entraînement au-delà des {max} plus récentes seront supprimées définitivement au prochain chargement.",
                "Limiter", kind: DialogKind.Warning))
            return;

        Result = result;
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBox.Visibility = Visibility.Visible;
    }
}

public sealed class HotkeyRow(HotkeyBinding binding) : INotifyPropertyChanged
{
    private bool _capturing;

    public HotkeyBinding Binding { get; } = binding;
    public string Label => HotkeyBinding.ActionLabel(Binding.Action);

    public string Glyph => Binding.Action switch
    {
        HotkeyAction.QuickSave => "\uE74E",
        HotkeyAction.ReloadLast => "\uE72C",
        HotkeyAction.LoadSelected => "\uE768",
        HotkeyAction.RestoreMainRun => "\uE80F",
        _ => "\uE737",
    };

    public string Description => Binding.Action switch
    {
        HotkeyAction.QuickSave => "Copie la partie en cours dans une nouvelle save.",
        HotkeyAction.ReloadLast => "Recharge la dernière save créée ou chargée (à l'écran titre).",
        HotkeyAction.LoadSelected => "Charge la save sélectionnée dans l'historique (à l'écran titre).",
        HotkeyAction.RestoreMainRun => "Revient à ta vraie partie (à l'écran titre).",
        _ => "Montre ou cache la fenêtre du logiciel.",
    };
    public string Text => _capturing && !Binding.IsBound ? "Appuie sur une touche…" : HotkeyText.Format(Binding);

    public bool Capturing
    {
        get => _capturing;
        set { _capturing = value; Changed(); }
    }

    public void Set(HotkeyModifiers modifiers, int vk)
    {
        Binding.Modifiers = vk == 0 ? HotkeyModifiers.None : modifiers;
        Binding.VirtualKey = vk;
        Changed();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
}
