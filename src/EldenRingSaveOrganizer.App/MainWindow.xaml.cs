using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.App;

public partial class MainWindow : Window
{
    private readonly AppController _controller;
    private readonly Action _exit;
    private readonly ObservableCollection<SaveRow> _rows = [];
    private readonly DispatcherTimer _gameTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _closingForReal;

    public MainWindow(AppController controller, Action exit)
    {
        InitializeComponent();
        _controller = controller;
        _exit = exit;
        Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
            AppIcon.Create().Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        SavesGrid.ItemsSource = _rows;
        _controller.Changed += Refresh;
        _gameTimer.Tick += (_, _) => UpdateGameText();
        _gameTimer.Start();
        Refresh();
    }

    public void CloseForReal()
    {
        _closingForReal = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closingForReal)
        {
            // Fermer la fenêtre ne quitte pas le logiciel : les raccourcis restent actifs.
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    public void ShowMessage(string title, string message, bool isError)
    {
        MessageText.Text = $"[{DateTime.Now:HH:mm:ss}] {title} — {message}";
        MessageText.Foreground = isError ? Brushes.DarkRed : Brushes.Black;
    }

    private void Refresh()
    {
        var hk = _controller.Settings.Hotkeys.ToDictionary(h => h.Action, HotkeyText.Format);
        string Label(string text, HotkeyAction a) => _controller.Settings.Hotkeys.First(h => h.Action == a).IsBound ? $"{text}  [{hk[a]}]" : text;
        SaveButton.Content = Label("Sauvegarder maintenant", HotkeyAction.QuickSave);
        LoadButton.Content = Label("Charger la sélection", HotkeyAction.LoadSelected);
        ReloadButton.Content = Label("Recharger la dernière save", HotkeyAction.ReloadLast);
        MainRunButton.Content = Label("Reprendre la partie principale", HotkeyAction.RestoreMainRun);

        ConfigErrorText.Text = _controller.ConfigurationError ?? "";
        ConfigErrorText.Visibility = _controller.ConfigurationError == null ? Visibility.Collapsed : Visibility.Visible;
        HotkeyErrorText.Text = string.Join("\n", _controller.HotkeyErrors.Select(e => "Raccourci non actif : " + e));
        HotkeyErrorText.Visibility = _controller.HotkeyErrors.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        var manager = _controller.Manager;
        if (manager == null)
        {
            _rows.Clear();
            CurrentText.Text = "Non configuré";
            TargetText.Text = "";
            UpdateGameText();
            return;
        }

        var status = manager.GetStatus();
        CurrentText.Text = status.OnMainRun
            ? "Partie en cours : ta partie principale"
            : $"Partie en cours : entraînement depuis « {status.CurrentBasedOn?.Name ?? "?"} »";
        TargetText.Text = (status.Target != null ? $"« Recharger » chargera : « {status.Target.Name} »" : "Aucune save à recharger pour l'instant.")
            + (status.OnMainRun ? "" : status.MainRunBackup != null
                ? $"   ·   Partie principale mise à l'abri le {status.MainRunBackup.CreatedAt:dd/MM à HH:mm}"
                : "");
        ReloadButton.IsEnabled = status.Target != null;
        MainRunButton.IsEnabled = !status.OnMainRun && status.MainRunBackup != null;

        string? selectedId = (SavesGrid.SelectedItem as SaveRow)?.Entry.Id ?? _controller.SelectedSaveId;
        _rows.Clear();
        foreach (var e in manager.Library.List())
        {
            if (e.Kind == SaveKind.PracticeBackup && ShowPracticeCheck.IsChecked != true) continue;
            _rows.Add(new SaveRow(e, manager.Library, status));
        }
        SavesGrid.SelectedItem = _rows.FirstOrDefault(r => r.Entry.Id == selectedId);
        UpdateGameText();
    }

    private void UpdateGameText()
    {
        GameText.Text = AppController.IsGameRunning
            ? "Elden Ring est lancé. Pour charger une save : quitte d'abord vers l'écran titre, charge la save, puis « Continuer »."
            : "Elden Ring n'est pas lancé.";
        GameText.Foreground = AppController.IsGameRunning ? Brushes.DarkGoldenrod : Brushes.Gray;
    }

    private SaveRow? Selected => SavesGrid.SelectedItem as SaveRow;

    private void SavesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Selected != null) _controller.SelectedSaveId = Selected.Entry.Id;
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) => Refresh();

    private async void Save_Click(object sender, RoutedEventArgs e) => await _controller.SaveNowAsync();

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row)
        {
            ShowMessage("Charger", "Sélectionne d'abord une save dans la liste.", true);
            return;
        }
        if (!ConfirmLoad(row.Entry.Name)) return;
        await _controller.LoadAsync(row.Entry.Id);
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLoad(_controller.Manager?.GetStatus().Target?.Name ?? "")) return;
        await _controller.ReloadAsync();
    }

    private async void MainRun_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLoad("ta partie principale")) return;
        await _controller.RestoreMainRunAsync();
    }

    /// <summary>Depuis la fenêtre on peut demander confirmation (pas depuis un raccourci en jeu).</summary>
    private bool ConfirmLoad(string name)
    {
        if (!AppController.IsGameRunning) return true;
        return MessageBox.Show(this,
            $"Elden Ring est lancé.\n\nEs-tu bien à l'écran titre ? Si tu es en jeu, le jeu réécrira sa save en quittant et le chargement de « {name} » sera perdu (ta partie en cours, elle, est toujours copiée avant).\n\nCharger maintenant ?",
            "Charger une save", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    private void Rename_Click(object sender, RoutedEventArgs e) => BeginRename();

    private void BeginRename()
    {
        if (Selected == null) return;
        SavesGrid.CurrentCell = new DataGridCellInfo(Selected, SavesGrid.Columns[1]);
        SavesGrid.BeginEdit();
    }

    private void SavesGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return; // en cours d'édition
        if (e.Key == Key.F2) { BeginRename(); e.Handled = true; }
        else if (e.Key == Key.Delete) { Delete_Click(sender, e); e.Handled = true; }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row || _controller.Manager is not { } manager) return;
        var status = manager.GetStatus();
        string warning = row.Entry.Id == status.MainRunBackup?.Id && !status.OnMainRun
            ? "\n\n⚠ C'est la copie de ta partie principale !"
            : "";
        if (MessageBox.Show(this,
                $"Mettre « {row.Entry.Name} » à la corbeille du logiciel ?\n\nElle sera déplacée dans le dossier « trash » de la bibliothèque (récupérable à la main).{warning}",
                "Supprimer", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        try
        {
            manager.Library.MoveToTrash(row.Entry);
            ShowMessage("Corbeille", $"« {row.Entry.Name} » déplacée dans {manager.Library.TrashPath}", false);
        }
        catch (Exception ex)
        {
            ShowMessage("Erreur", ex.Message, true);
        }
        Refresh();
    }

    private void ShowInExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } row)
            Process.Start("explorer.exe", $"/select,\"{Path.Combine(row.Entry.DirectoryPath, SaveLibrary.SaveFileName)}\"");
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        string path = _controller.Settings.LibraryPath;
        Directory.CreateDirectory(path);
        Process.Start("explorer.exe", $"\"{path}\"");
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(_controller.Settings) { Owner = this };
        if (window.ShowDialog() == true)
        {
            _controller.ApplySettings(window.Result);
            ShowMessage("Paramètres", "Enregistrés.", false);
        }
    }
}

/// <summary>Ligne de la liste ; renommer / modifier les notes enregistre aussitôt.</summary>
public sealed class SaveRow(SaveEntry entry, SaveLibrary library, OrganizerStatus status)
{
    public SaveEntry Entry { get; } = entry;

    public string Marker =>
        status.CurrentBasedOn?.Id == Entry.Id ? "▶ en cours"
        : status.Target?.Id == Entry.Id ? "↻ à recharger"
        : status.MainRunBackup?.Id == Entry.Id && !status.OnMainRun ? "★ principale"
        : !Entry.IsValid ? "⚠ incomplète"
        : "";

    public string KindLabel => Entry.KindLabel;
    public string DateText => Entry.CreatedAt.ToString("dd/MM/yyyy HH:mm:ss");

    public string Name
    {
        get => Entry.Name;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == Entry.Name) return;
            Entry.Name = value.Trim();
            library.Update(Entry);
        }
    }

    public string Notes
    {
        get => Entry.Notes;
        set
        {
            if (value == Entry.Notes) return;
            Entry.Notes = value;
            library.Update(Entry);
        }
    }
}
