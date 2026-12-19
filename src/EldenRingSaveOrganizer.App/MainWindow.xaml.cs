using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.App;

public partial class MainWindow : Window
{
    private const string HeadKey = "HEAD";

    private readonly AppController _controller;
    private readonly DispatcherTimer _gameTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };
    private OrganizerStatus? _status;
    private bool _closingForReal;
    private bool _refreshing;

    public MainWindow(AppController controller, Action exit)
    {
        InitializeComponent();
        WindowTheme.Apply(this);
        _controller = controller;
        _ = exit;

        var logo = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
            AppIcon.Create().Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        Icon = logo;
        LogoImage.Source = logo;

        _controller.Changed += Refresh;
        _gameTimer.Tick += (_, _) => UpdateStatusBar();
        _gameTimer.Start();
        _toastTimer.Tick += (_, _) => HideToast();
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

    // ================================================================= Rafraîchissement

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            UpdateHotkeyChips();
            UpdateStatusBar();

            var manager = _controller.Manager;
            if (manager == null)
            {
                _status = null;
                Timeline.ItemsSource = null;
                ShowEmpty("Logiciel non configuré", _controller.ConfigurationError ?? "Ouvre les paramètres pour indiquer ta save.");
                SetHero(null, 0);
                ShowDetails(null);
                return;
            }

            _status = manager.GetStatus();

            var all = manager.Library.List();
            string search = SearchBox.Text.Trim();
            bool showAuto = ShowAutoCheck.IsChecked == true;
            bool Visible(SaveEntry e) =>
                (showAuto || e.Kind != SaveKind.PracticeBackup || e.Id == _status.HeadId) &&
                (search.Length == 0 || e.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                                    || e.Notes.Contains(search, StringComparison.CurrentCultureIgnoreCase));

            var rows = SaveGraph.Build(all, _status.HeadId, _status.OnMainRun, Visible);
            var byId = all.ToDictionary(e => e.Id);
            var items = rows.Select(r => new TimelineItem(r, _status, byId)).ToList();
            SetHero(_status, rows.Count > 0 ? rows[0].Color : 0);

            string? selectedKey = (Timeline.SelectedItem as TimelineItem)?.Key ?? _controller.SelectedSaveId;
            Timeline.ItemsSource = items;
            Timeline.SelectedItem = items.FirstOrDefault(i => i.Key == selectedKey);

            int saves = all.Count(e => e.Kind == SaveKind.Manual);
            CountText.Text = $"{saves} save{(saves > 1 ? "s" : "")} · {all.Count - saves} copie{(all.Count - saves > 1 ? "s" : "")} auto";

            if (all.Count == 0) ShowEmpty("Aucune save pour l'instant", "Lance le jeu et appuie sur le raccourci « Sauvegarder ».");
            else EmptyState.Visibility = Visibility.Collapsed;

            ShowDetails(Timeline.SelectedItem as TimelineItem);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void ShowEmpty(string title, string text)
    {
        EmptyTitle.Text = title;
        EmptyText.Text = text;
        EmptyState.Visibility = Visibility.Visible;
    }

    private void SetHero(OrganizerStatus? status, int lane)
    {
        if (status == null)
        {
            HeroTitle.Text = "Non configuré";
            HeroSubtitle.Text = _controller.ConfigurationError ?? "";
            HeroIcon.Text = "\uE7BA";
            HeroIcon.Foreground = (Brush)FindResource("Danger");
            HeroIconBg.Background = (Brush)FindResource("DangerSoft");
            SaveButton.IsEnabled = ReloadButton.IsEnabled = MainRunButton.IsEnabled = false;
            return;
        }

        SaveButton.IsEnabled = true;
        if (status.OnMainRun)
        {
            HeroTitle.Text = "Partie principale";
            HeroIcon.Text = "\uE80F";
            HeroSubtitle.Text = "Ta vraie progression. Sauvegarde avant un passage difficile pour pouvoir le refaire.";
            lane = 0;
        }
        else
        {
            HeroTitle.Text = $"Branche « {status.CurrentBasedOn?.Name ?? "?"} »";
            HeroIcon.Text = "\uE7FC";
            HeroSubtitle.Text = status.MainRunBackup != null
                ? $"Entraînement. Ta partie principale est à l'abri depuis le {status.MainRunBackup.CreatedAt:dd/MM à HH:mm}."
                : "Entraînement depuis une save.";
        }

        HeroIcon.Foreground = LaneColors.BrushOf(lane);
        HeroIconBg.Background = LaneColors.SoftBrushOf(lane);
        ReloadButton.IsEnabled = status.Target != null;
        ReloadButton.ToolTip = status.Target != null ? $"Recharger « {status.Target.Name} »" : "Crée ou charge d'abord une save";
        MainRunButton.IsEnabled = !status.OnMainRun && status.MainRunBackup != null;
    }

    private void UpdateHotkeyChips()
    {
        void Set(Border chip, TextBlock text, HotkeyAction action)
        {
            var b = _controller.Settings.Hotkeys.First(h => h.Action == action);
            chip.Visibility = b.IsBound ? Visibility.Visible : Visibility.Collapsed;
            text.Text = HotkeyText.Format(b);
        }
        Set(SaveChip, SaveKey, HotkeyAction.QuickSave);
        Set(ReloadChip, ReloadKey, HotkeyAction.ReloadLast);
        Set(MainRunChip, MainRunKey, HotkeyAction.RestoreMainRun);
    }

    private void UpdateStatusBar()
    {
        bool running = AppController.IsGameRunning;
        GameDot.Fill = running ? (Brush)FindResource("Success") : (Brush)FindResource("Faint");
        GameText.Text = running
            ? "Elden Ring est lancé : pour charger une save, quitte d'abord vers l'écran titre."
            : "Elden Ring n'est pas lancé.";

        var warnings = new List<string>();
        if (_controller.ConfigurationError != null) warnings.Add(_controller.ConfigurationError);
        warnings.AddRange(_controller.HotkeyErrors.Select(e => "Raccourci inactif : " + e));
        WarningText.Text = string.Join("   ·   ", warnings);
        WarningText.ToolTip = warnings.Count > 0 ? string.Join("\n", warnings) : null;
    }

    // ================================================================= Détails

    private TimelineItem? Selected => Timeline.SelectedItem as TimelineItem;

    /// <summary>Sélectionne la save manuelle la plus récente (utilisé pour les captures).</summary>
    internal void SelectFirstSave() =>
        Timeline.SelectedItem = (Timeline.ItemsSource as IEnumerable<TimelineItem>)?.FirstOrDefault(i => i.Entry?.Kind == SaveKind.Manual);

    private void ShowDetails(TimelineItem? item)
    {
        DetailsEmpty.Visibility = item == null ? Visibility.Visible : Visibility.Collapsed;
        DetailsHead.Visibility = item is { Row.IsHead: true } ? Visibility.Visible : Visibility.Collapsed;
        DetailsSave.Visibility = item is { Entry: not null } ? Visibility.Visible : Visibility.Collapsed;
        if (item == null || _status == null) return;

        var lib = _controller.Manager!.Library;
        if (item.Entry is not { } e)
        {
            HeadTitle.Text = _status.OnMainRun ? "Partie principale" : $"Branche « {_status.CurrentBasedOn?.Name} »";
            HeadText.Text = _status.OnMainRun
                ? "C'est ta partie telle qu'elle est dans le jeu en ce moment. Elle n'est pas encore sauvegardée ici : appuie sur « Sauvegarder » pour créer un point de retour."
                : "Tu joues une partie issue d'une save. Tout ce que tu fais ici est dans une branche à part : ta partie principale n'est pas touchée et tu peux la reprendre à tout moment.";
            HeadInfo.Children.Clear();
            AddInfo(HeadInfo, "Issue de", lib.Get(_status.HeadId)?.Name ?? "—");
            if (!_status.OnMainRun && _status.MainRunBackup != null)
                AddInfo(HeadInfo, "Partie principale", $"à l'abri ({Relative(_status.MainRunBackup.CreatedAt)})");
            AddInfo(HeadInfo, "Fichier du jeu", _controller.Settings.SaveFilePath);
            return;
        }

        DetailDot.Fill = LaneColors.BrushOf(item.Row.Color);
        DetailKind.Text = e.KindLabel.ToUpperInvariant();
        NameBox.Text = e.Name;
        NotesBox.Text = e.Notes;
        DetailLoadText.Text = e.Kind is SaveKind.MainRunBackup or SaveKind.Initial
            ? "Revenir à cet état de la partie principale"
            : "Charger cette save";

        DetailInfo.Children.Clear();
        AddInfo(DetailInfo, "Branche", e.OnMainLine ? "Partie principale" : "Entraînement");
        AddInfo(DetailInfo, "Créée", $"{e.CreatedAt:dddd d MMMM yyyy à HH:mm:ss}");
        AddInfo(DetailInfo, "Issue de", lib.Get(e.ParentId)?.Name ?? "—");
        AddInfo(DetailInfo, "Intégrité", e.IsValid ? "Vérifiée (checksums OK)" : "⚠ Copiée pendant une écriture du jeu", !e.IsValid);
        AddInfo(DetailInfo, "Taille", $"{e.SizeBytes / 1024.0 / 1024.0:0.0} Mo{(e.HasBak ? " + .bak" : "")}");
    }

    private void AddInfo(Panel panel, string label, string value, bool warning = false)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(new TextBlock { Text = label, Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
        var v = new TextBlock
        {
            Text = value, TextWrapping = TextWrapping.Wrap, FontSize = 12,
            Foreground = warning ? (Brush)FindResource("Danger") : (Brush)FindResource("Text"),
        };
        Grid.SetColumn(v, 1);
        g.Children.Add(v);
        panel.Children.Add(g);
    }

    internal static string Relative(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalSeconds < 60) return "à l'instant";
        if (d.TotalMinutes < 60) return $"il y a {(int)d.TotalMinutes} min";
        if (d.TotalHours < 24 && t.Date == DateTime.Today) return $"il y a {(int)d.TotalHours} h";
        if (t.Date == DateTime.Today.AddDays(-1)) return $"hier à {t:HH:mm}";
        return t.Year == DateTime.Now.Year ? $"{t:d MMM à HH:mm}" : $"{t:d MMM yyyy}";
    }

    private void Timeline_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing) return;
        if (Selected?.Entry != null) _controller.SelectedSaveId = Selected.Entry.Id;
        ShowDetails(Selected);
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) => Refresh();

    // ================================================================= Édition

    private void CommitName()
    {
        if (Selected?.Entry is not { } e || _controller.Manager is not { } m) return;
        string name = NameBox.Text.Trim();
        if (name.Length == 0 || name == e.Name) { NameBox.Text = e.Name; return; }
        e.Name = name;
        m.Library.Update(e);
        Refresh();
    }

    private void NameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { CommitName(); Timeline.Focus(); e.Handled = true; }
        else if (e.Key == Key.Escape && Selected?.Entry is { } entry) { NameBox.Text = entry.Name; Timeline.Focus(); e.Handled = true; }
    }

    private void NameBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitName();

    private void NotesBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Selected?.Entry is not { } entry || _controller.Manager is not { } m || NotesBox.Text == entry.Notes) return;
        entry.Notes = NotesBox.Text;
        m.Library.Update(entry);
        Refresh();
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.Entry == null) return;
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void RowMenu_Opened(object sender, RoutedEventArgs e)
    {
        bool isSave = Selected?.Entry != null;
        MenuLoad.IsEnabled = MenuRename.IsEnabled = MenuExplorer.IsEnabled = MenuDelete.IsEnabled = isSave;
    }

    // ================================================================= Actions

    private async void Save_Click(object sender, RoutedEventArgs e) => await _controller.SaveNowAsync();

    private async void LoadSelected_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.Entry is not { } entry) return;
        if (!ConfirmLoad(entry.Name)) return;
        await _controller.LoadAsync(entry.Id);
    }

    private void Timeline_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject) is { } src && ItemsControl.ContainerFromElement(Timeline, src) is ListBoxItem)
            LoadSelected_Click(sender, e);
    }

    private void Timeline_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter: LoadSelected_Click(sender, e); e.Handled = true; break;
            case Key.Delete: Delete_Click(sender, e); e.Handled = true; break;
            case Key.F2: Rename_Click(sender, e); e.Handled = true; break;
        }
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmLoad(_status?.Target?.Name ?? "")) return;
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
        return ThemedDialog.Confirm(this, "Es-tu à l'écran titre ?",
            $"Elden Ring est lancé. Si tu es en pleine partie, le jeu réécrira sa save en quittant et le chargement de « {name} » sera annulé.\n\nTa partie en cours est de toute façon copiée avant.",
            "Charger", kind: DialogKind.Warning);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.Entry is not { } entry || _controller.Manager is not { } manager || _status == null) return;
        bool isMainCopy = entry.Id == _status.MainRunBackup?.Id && !_status.OnMainRun;
        string message = $"« {entry.Name} » sera déplacée dans le dossier « trash » de la bibliothèque. Tu pourras la récupérer à la main.";
        if (isMainCopy) message += "\n\n⚠ C'est la copie de ta partie principale : sans elle, « Partie principale » ne pourra plus te ramener à ta vraie partie.";
        if (!ThemedDialog.Confirm(this, "Mettre à la corbeille ?", message, "Mettre à la corbeille", kind: DialogKind.Danger))
            return;
        try
        {
            manager.Trash(entry.Id);
            ShowMessage("Mise à la corbeille", $"« {entry.Name} »", false);
        }
        catch (Exception ex)
        {
            ShowMessage("Erreur", ex.Message, true);
        }
        Refresh();
    }

    private void ShowInExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.Entry is { } entry)
            Process.Start("explorer.exe", $"/select,\"{Path.Combine(entry.DirectoryPath, SaveLibrary.SaveFileName)}\"");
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
            ShowMessage("Paramètres enregistrés", _controller.HotkeyErrors.Count == 0 ? "Les raccourcis sont actifs." : "Certains raccourcis n'ont pas pu être activés.", _controller.HotkeyErrors.Count > 0);
        }
    }

    // ================================================================= Notification

    public void ShowMessage(string title, string message, bool isError)
    {
        ToastTitle.Text = title;
        ToastText.Text = message;
        var accent = isError ? (SolidColorBrush)FindResource("Danger") : (SolidColorBrush)FindResource("Success");
        ToastIcon.Text = isError ? "\uE783" : "\uE73E";
        ToastIcon.Foreground = accent;
        ToastIconBg.Background = new SolidColorBrush(Color.FromArgb(0x26, accent.Color.R, accent.Color.G, accent.Color.B));

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        ToastShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)));
    }
}

public sealed record Badge(string Text, Brush Background, Brush Foreground);

/// <summary>Une ligne de l'historique : un point du graphe et ses textes.</summary>
public sealed class TimelineItem
{
    private static readonly Brush TextBrush = (Brush)Application.Current.FindResource("Text");
    private static readonly Brush MutedBrush = (Brush)Application.Current.FindResource("Muted");

    public GraphRow Row { get; }
    public SaveEntry? Entry => Row.Entry;
    public string Key => Entry?.Id ?? "HEAD";
    public string Title { get; }
    public string Subtitle { get; }
    public FontWeight TitleWeight { get; }
    public Brush TitleBrush { get; }
    public List<Badge> Badges { get; } = [];

    public TimelineItem(GraphRow row, OrganizerStatus status, IReadOnlyDictionary<string, SaveEntry> byId)
    {
        Row = row;
        var laneBrush = LaneColors.BrushOf(row.Color);
        var laneSoft = LaneColors.SoftBrushOf(row.Color);

        if (row.Entry is not { } e)
        {
            Title = "Partie en cours";
            TitleWeight = FontWeights.SemiBold;
            TitleBrush = laneBrush;
            string from = status.HeadId != null && byId.TryGetValue(status.HeadId, out var head) ? $" depuis « {head.Name} »" : "";
            Subtitle = (status.OnMainRun ? "Partie principale" : "Branche d'entraînement") + " · dans le jeu" + from;
            Badges.Add(new Badge("TU ES ICI", laneSoft, laneBrush));
            return;
        }

        bool manual = e.Kind == SaveKind.Manual;
        Title = e.Name;
        TitleWeight = manual ? FontWeights.SemiBold : FontWeights.Normal;
        TitleBrush = manual ? TextBrush : MutedBrush;

        var parts = new List<string> { e.KindLabel, MainWindow.Relative(e.CreatedAt) };
        string note = e.Notes.Split('\n')[0].Trim();
        if (note.Length > 0) parts.Add(note);
        Subtitle = string.Join("  ·  ", parts);

        var blue = LaneColors.BrushOf(1);
        if (status.Target?.Id == e.Id) Badges.Add(new Badge("À RECHARGER", LaneColors.SoftBrushOf(1), blue));
        if (!status.OnMainRun && status.MainRunBackup?.Id == e.Id)
            Badges.Add(new Badge("PARTIE PRINCIPALE", LaneColors.SoftBrushOf(0), LaneColors.BrushOf(0)));
        if (row.StartsBranch && !e.OnMainLine) Badges.Add(new Badge("NOUVELLE BRANCHE", laneSoft, laneBrush));
        if (!e.IsValid)
            Badges.Add(new Badge("INCOMPLÈTE", (Brush)Application.Current.FindResource("DangerSoft"), (Brush)Application.Current.FindResource("Danger")));
    }
}
