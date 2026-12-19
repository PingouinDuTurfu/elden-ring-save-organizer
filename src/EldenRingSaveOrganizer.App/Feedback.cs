namespace EldenRingSaveOrganizer.App;

/// <summary>Sons de confirmation : utiles car en plein écran on ne voit pas le logiciel.</summary>
public static class Feedback
{
    public static bool Enabled { get; set; } = true;

    /// <summary>Un bip aigu.</summary>
    public static void Saved() => Play((1200, 120));

    /// <summary>Deux bips montants.</summary>
    public static void Loaded() => Play((800, 100), (1300, 140));

    /// <summary>Bip grave et long.</summary>
    public static void Error() => Play((300, 450));

    private static void Play(params (int freq, int ms)[] tones)
    {
        if (!Enabled) return;
        Task.Run(() =>
        {
            try
            {
                foreach (var (freq, ms) in tones) Console.Beep(freq, ms);
            }
            catch
            {
                System.Media.SystemSounds.Asterisk.Play();
            }
        });
    }
}
