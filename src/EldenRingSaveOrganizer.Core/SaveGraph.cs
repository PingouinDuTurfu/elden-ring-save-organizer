namespace EldenRingSaveOrganizer.Core;

/// <summary>Un trait du graphe dans une ligne : de la colonne <see cref="FromLane"/> vers <see cref="ToLane"/>.</summary>
public readonly record struct GraphSegment(int FromLane, int ToLane, int Color);

/// <summary>Une ligne du graphe : un point (save ou partie en cours) et les traits qui la traversent.</summary>
public sealed class GraphRow
{
    /// <summary>null pour la ligne « partie en cours » (HEAD).</summary>
    public SaveEntry? Entry { get; init; }
    public bool IsHead => Entry == null;
    public int Lane { get; init; }
    /// <summary>Couleur de la branche : 0 = partie principale, puis 1, 2, 3… une par branche.</summary>
    public int Color { get; init; }
    public bool OnMainLine { get; init; }
    /// <summary>Traits de la moitié haute (du haut de la ligne vers le point).</summary>
    public List<GraphSegment> Upper { get; } = [];
    /// <summary>Traits de la moitié basse (du point vers le bas de la ligne).</summary>
    public List<GraphSegment> Lower { get; } = [];
    /// <summary>Nombre de colonnes du graphe entier (identique pour toutes les lignes).</summary>
    public int LaneCount { get; set; }
    /// <summary>Le point démarre une branche (son parent est sur une autre colonne).</summary>
    public bool StartsBranch { get; set; }
}

/// <summary>
/// Disposition façon <c>git log --graph</c> : lignes de la plus récente à la plus ancienne,
/// la partie principale toujours en colonne 0, une colonne par branche d'entraînement.
/// </summary>
public static class SaveGraph
{
    private const string HeadKey = "\u0001HEAD";

    public static List<GraphRow> Build(
        IReadOnlyList<SaveEntry> entries,
        string? headParentId,
        bool headOnMainLine,
        Func<SaveEntry, bool>? isVisible = null)
    {
        isVisible ??= _ => true;
        var byId = entries.ToDictionary(e => e.Id);

        // Ancêtre visible le plus proche (les saves masquées sont « traversées »).
        string? VisibleAncestor(string? id)
        {
            for (int hops = 0; id != null && hops < 10_000; hops++)
            {
                if (!byId.TryGetValue(id, out var e)) return null;
                if (isVisible(e)) return e.Id;
                id = e.ParentId;
            }
            return null;
        }

        var nodes = new List<(string Key, SaveEntry? Entry, string? Parent, bool Main)>
        {
            (HeadKey, null, VisibleAncestor(headParentId), headOnMainLine),
        };
        nodes.AddRange(entries.Where(isVisible)
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => (e.Id, (SaveEntry?)e, VisibleAncestor(e.ParentId), e.OnMainLine)));

        // Un parent doit apparaître plus bas (plus ancien), sinon on coupe le lien.
        var position = nodes.Select((n, i) => (n.Key, i)).ToDictionary(x => x.Key, x => x.i);
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.Parent != null && (!position.TryGetValue(n.Parent, out int p) || p <= i))
                nodes[i] = n with { Parent = null };
        }

        const int BranchColors = 6;
        var active = new List<string?>(); // colonne -> id attendu plus bas
        var colors = new List<int>();     // colonne -> couleur de la branche qui l'occupe
        int nextColor = 1;
        var rows = new List<GraphRow>(nodes.Count);
        foreach (var (key, entry, parent, main) in nodes)
        {
            var matching = Enumerable.Range(0, active.Count).Where(l => active[l] == key).ToList();
            int lane;
            if (matching.Count > 0)
            {
                lane = main && matching.Contains(0) ? 0 : matching.Min();
            }
            else if (main && (active.Count == 0 || active[0] == null))
            {
                lane = 0;
            }
            else
            {
                lane = 1;
                while (lane < active.Count && active[lane] != null) lane++;
            }
            while (active.Count <= lane) { active.Add(null); colors.Add(0); }
            if (matching.Count == 0)
            {
                // Nouvelle branche : nouvelle couleur (la partie principale garde l'or).
                colors[lane] = main && lane == 0 ? 0 : nextColor;
                if (colors[lane] != 0) nextColor = nextColor % BranchColors + 1;
            }

            var row = new GraphRow { Entry = entry, Lane = lane, Color = colors[lane], OnMainLine = main };

            for (int l = 0; l < active.Count; l++)
            {
                if (active[l] == null) continue;
                // Une branche qui rejoint ce point garde sa couleur jusqu'au point.
                row.Upper.Add(new GraphSegment(l, active[l] == key ? lane : l, colors[l]));
            }

            foreach (int l in matching) active[l] = null;
            active[lane] = parent;

            for (int l = 0; l < active.Count; l++)
                if (active[l] != null) row.Lower.Add(new GraphSegment(l, l, colors[l]));

            while (active.Count > 0 && active[^1] == null)
            {
                active.RemoveAt(active.Count - 1);
                colors.RemoveAt(colors.Count - 1);
            }
            rows.Add(row);
        }

        // Un point démarre une branche quand son parent est sur une autre colonne.
        var laneOf = rows.Where(r => r.Entry != null).ToDictionary(r => r.Entry!.Id, r => r.Lane);
        foreach (var (row, node) in rows.Zip(nodes))
            row.StartsBranch = node.Parent != null && laneOf.TryGetValue(node.Parent, out int pl) && pl != row.Lane;

        int laneCount = rows.Count == 0 ? 1 : rows.Max(r =>
            Math.Max(r.Lane, r.Upper.Concat(r.Lower).Select(s => Math.Max(s.FromLane, s.ToLane)).DefaultIfEmpty(0).Max()) + 1);
        foreach (var r in rows) r.LaneCount = laneCount;
        return rows;
    }
}
