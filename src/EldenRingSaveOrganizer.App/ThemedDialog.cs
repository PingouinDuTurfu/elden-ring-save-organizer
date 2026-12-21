using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace EldenRingSaveOrganizer.App;

public enum DialogKind { Info, Question, Warning, Danger }

/// <summary>Boîte de dialogue au style du logiciel (remplace MessageBox).</summary>
public sealed class ThemedDialog : Window
{
    private readonly TextBox? _input;

    private ThemedDialog(string title, string message, string primary, string? secondary, DialogKind kind, string? input = null)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = (FontFamily)Application.Current.FindResource("UiFont");

        var (glyph, accent) = kind switch
        {
            DialogKind.Danger => ("\uE74D", (Brush)Res("Danger")),
            DialogKind.Warning => ("\uE7BA", (Brush)Res("Gold")),
            DialogKind.Question => ("\uE9CE", (Brush)Res("Gold")),
            _ => ("\uE946", (Brush)Res("Gold")),
        };

        var icon = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(((SolidColorBrush)accent).Color) { Opacity = 0.15 },
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = glyph, FontFamily = (FontFamily)Res("IconFont"), FontSize = 18, Foreground = accent,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var text = new StackPanel { Margin = new Thickness(16, 0, 0, 0), MaxWidth = 440 };
        text.Children.Add(new TextBlock
        {
            Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = (Brush)Res("Text"),
            FontFamily = (FontFamily)Res("DisplayFont"), TextWrapping = TextWrapping.Wrap,
        });
        text.Children.Add(new TextBlock
        {
            Text = message, Margin = new Thickness(0, 8, 0, 0), Foreground = (Brush)Res("Muted"),
            TextWrapping = TextWrapping.Wrap, LineHeight = 20, FontSize = 13,
        });

        if (input != null)
        {
            _input = new TextBox { Text = input, Margin = new Thickness(0, 14, 0, 0), FontSize = 14 };
            text.Children.Add(_input);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        if (secondary != null)
        {
            var cancel = new Button { Content = secondary, IsCancel = true, MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
            cancel.Click += (_, _) => { DialogResult = false; };
            buttons.Children.Add(cancel);
        }
        var ok = new Button
        {
            Content = primary, IsDefault = true, MinWidth = 100,
            Style = (Style)Res(kind == DialogKind.Danger ? "DangerButton" : "PrimaryButton"),
        };
        if (secondary == null) ok.IsCancel = true;
        ok.Click += (_, _) => { DialogResult = true; };
        buttons.Children.Add(ok);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(icon);
        Grid.SetColumn(text, 1);
        body.Children.Add(text);

        var root = new StackPanel();
        root.Children.Add(body);
        root.Children.Add(buttons);

        Content = new Border
        {
            Margin = new Thickness(24),
            Padding = new Thickness(24, 22, 24, 20),
            CornerRadius = new CornerRadius(12),
            Background = (Brush)Res("Surface"),
            BorderBrush = (Brush)Res("BorderBrush"),
            BorderThickness = new Thickness(1),
            MinWidth = 380,
            Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Opacity = 0.6, Color = Colors.Black },
            Child = root,
        };

        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Loaded += (_, _) =>
        {
            if (_input != null) { _input.Focus(); _input.SelectAll(); }
            else ok.Focus();
        };
    }

    private static object Res(string key) => Application.Current.FindResource(key);

    /// <summary>Demande une confirmation ; renvoie true si l'utilisateur valide.</summary>
    public static bool Confirm(Window? owner, string title, string message, string primary, string secondary = "Annuler",
        DialogKind kind = DialogKind.Question)
    {
        var d = new ThemedDialog(title, message, primary, secondary, kind);
        if (owner is { IsVisible: true }) d.Owner = owner;
        else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return d.ShowDialog() == true;
    }

    /// <summary>Demande un texte ; renvoie null si l'utilisateur annule.</summary>
    public static string? Prompt(Window? owner, string title, string message, string initial, string primary = "Valider")
    {
        var d = new ThemedDialog(title, message, primary, "Annuler", DialogKind.Question, initial);
        if (owner is { IsVisible: true }) d.Owner = owner;
        else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return d.ShowDialog() == true ? d._input!.Text.Trim() : null;
    }

    public static void Info(Window? owner, string title, string message, DialogKind kind = DialogKind.Info)
    {
        var d = new ThemedDialog(title, message, "OK", null, kind);
        if (owner is { IsVisible: true }) d.Owner = owner;
        else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        d.ShowDialog();
    }
}
