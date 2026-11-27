using System;
using System.Collections.Generic;
using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Recompiled;
using Sotn;

namespace RecompOne.SoTN.Android;

/// <summary>One tracked progression item as captured on the game thread.</summary>
internal readonly record struct TrackerMark(bool Owned, bool Active);

/// <summary>
/// Progression-item tracker for the lower screen. The item list and memory addresses
/// come from the desktop tracker (patches/tracker/Tracker.cs); icons are the same PNGs,
/// packaged as Android assets under tracker/.
/// </summary>
internal static class CompanionTracker
{
    public static readonly (string Title, Tracker.Entry[] Entries)[] Groups =
    [
        ("RELICS", Tracker.Relics),
        ("VLAD RELICS", Tracker.VladRelics),
        ("KEY ITEMS", Tracker.KeyItems),
    ];

    public static readonly int Count = Tracker.Relics.Length + Tracker.VladRelics.Length + Tracker.KeyItems.Length;

    /// <summary>Game thread only. <paramref name="equipped"/> is the 7 worn slot ids.</summary>
    public static TrackerMark[] Read(RecompOne.Runtime.Memory.IMemory m, int[] equipped)
    {
        var marks = new TrackerMark[Count];
        int i = 0;
        foreach (var (_, entries) in Groups)
            foreach (var e in entries)
                marks[i++] = Mark(m, e, equipped);
        return marks;
    }

    static TrackerMark Mark(RecompOne.Runtime.Memory.IMemory m, Tracker.Entry e, int[] equipped)
    {
        if (e.Kind == Tracker.Kind.Relic)
        {
            int id = (int)(e.Address - Tracker.RelicBase);
            int flags = Inventory.GetRelic(id);
            return new((flags & Tracker.RelicFlagFound) != 0, (flags & Tracker.RelicFlagActive) != 0);
        }

        // Key items: a count in the bag, or worn. A worn item has a bag count of zero,
        // so the desktop tracker's count-only check misses e.g. equipped Holy Glasses.
        foreach (uint a in e.Addresses)
        {
            if (m.ReadU8(a) != 0) return new(true, false);
            bool body = a >= Tracker.EquipBodyBase;
            int id = (int)(a - (body ? Tracker.EquipBodyBase : Tracker.EquipHandBase));
            for (int slot = body ? 2 : 0; slot < (body ? 7 : 2); slot++)
                if (slot < equipped.Length && equipped[slot] == id) return new(true, false);
        }
        return new(false, false);
    }

    public static string IconAsset(Tracker.Entry e)
    {
        var sb = new StringBuilder();
        foreach (var p in e.Icon.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            sb.Append(char.ToUpperInvariant(p[0])).Append(p.AsSpan(1));
        return $"tracker/{sb}.png";
    }
}

/// <summary>The TRACKER page: icon grids per group, a found count and a tap-to-name caption.</summary>
internal sealed class TrackerPage : LinearLayout
{
    const int Columns = 6;
    readonly List<(Tracker.Entry Entry, ImageView View)> _cells = new();
    readonly List<(TextView Heading, string Title, int Start, int Length)> _headings = new();
    readonly TextView _caption;
    readonly Dictionary<string, Bitmap?> _bitmaps = new();
    TrackerMark[]? _rendered;
    int _selected = -1;

    static readonly ColorMatrixColorFilter Gray = MakeGray();

    public TrackerPage(Context context) : base(context)
    {
        Orientation = Orientation.Vertical;
        int pad = SotnCompanionSkin.Dp(context, 6);
        var scroll = new ScrollView(context);
        var body = new LinearLayout(context) { Orientation = Orientation.Vertical };
        scroll.AddView(body);

        int index = 0;
        foreach (var (title, entries) in CompanionTracker.Groups)
        {
            var heading = SotnCompanionSkin.Heading(context, title);
            body.AddView(heading);
            _headings.Add((heading, title, index, entries.Length));
            LinearLayout? row = null;
            for (int i = 0; i < entries.Length; i++)
            {
                if (i % Columns == 0)
                {
                    row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
                    body.AddView(row, new LayoutParams(LayoutParams.MatchParent, LayoutParams.WrapContent) { BottomMargin = pad });
                }
                var cell = new SquareImageView(context);
                cell.SetScaleType(ImageView.ScaleType.FitCenter);
                cell.SetPadding(pad, pad, pad, pad);
                cell.Background = SotnCompanionSkin.Frame(context, SotnSurface.Item);
                cell.ContentDescription = entries[i].Name;
                var bmp = Load(entries[i]);
                if (bmp != null)
                {
                    var d = new BitmapDrawable(Resources, bmp);
                    d.SetFilterBitmap(false);
                    cell.SetImageDrawable(d);
                }
                int cellIndex = index + i;
                cell.Click += (_, _) => { _selected = cellIndex; UpdateCaption(); };
                row!.AddView(cell, new LayoutParams(0, LayoutParams.WrapContent, 1) { LeftMargin = pad / 2, RightMargin = pad / 2 });
                _cells.Add((entries[i], cell));
            }
            // Pad the last row so icons keep the same width as full rows.
            int rem = entries.Length % Columns;
            if (rem != 0)
                for (int k = rem; k < Columns; k++)
                    row!.AddView(new View(context), new LayoutParams(0, 1, 1) { LeftMargin = pad / 2, RightMargin = pad / 2 });
            index += entries.Length;
        }

        AddView(scroll, new LayoutParams(LayoutParams.MatchParent, 0, 1));
        _caption = SotnCompanionSkin.Text(context, "Tap an icon to see its name.", 13);
        _caption.SetTextColor(SotnCompanionSkin.Muted);
        _caption.SetPadding(pad * 2, pad, pad * 2, pad);
        _caption.Background = SotnCompanionSkin.Frame(context, SotnSurface.Inset);
        AddView(_caption, new LayoutParams(LayoutParams.MatchParent, LayoutParams.WrapContent) { TopMargin = pad });
    }

    Bitmap? Load(Tracker.Entry e)
    {
        string path = CompanionTracker.IconAsset(e);
        if (_bitmaps.TryGetValue(path, out var cached)) return cached;
        Bitmap? bmp = null;
        try
        {
            using var stream = Context!.Assets!.Open(path);
            bmp = BitmapFactory.DecodeStream(stream);
        }
        catch (Java.IO.IOException) { }
        catch (System.IO.IOException) { }
        _bitmaps[path] = bmp;
        return bmp;
    }

    public void Render(CompanionSnapshot state)
    {
        var marks = state.Tracker;
        if (marks != null && _rendered != null && marks.AsSpan().SequenceEqual(_rendered)) return;
        _rendered = marks;
        for (int i = 0; i < _cells.Count; i++)
        {
            var mark = marks != null && i < marks.Length ? marks[i] : default;
            var view = _cells[i].View;
            view.SetColorFilter(mark.Owned ? null : Gray);
            view.ImageAlpha = mark.Owned ? (_cells[i].Entry.Kind == Tracker.Kind.Relic && !mark.Active ? 170 : 255) : 70;
        }
        foreach (var (heading, title, start, length) in _headings)
        {
            int found = 0;
            for (int i = start; i < start + length; i++)
                if (marks != null && i < marks.Length && marks[i].Owned) found++;
            heading.Text = $"{title} · {found}/{length}";
        }
        UpdateCaption();
    }

    void UpdateCaption()
    {
        if (_selected < 0 || _selected >= _cells.Count) return;
        var e = _cells[_selected].Entry;
        var mark = _rendered != null && _selected < _rendered.Length ? _rendered[_selected] : default;
        string status = !mark.Owned ? "not found" : e.Kind == Tracker.Kind.Relic ? (mark.Active ? "found · ON" : "found · OFF") : "found";
        _caption.Text = e.Name == "Thrust Sword"
            ? $"Thrust Sword (Estoc, Claymore, Flamberge, Zweihander or Obsidian Sword) · {status}"
            : $"{e.Name} · {status}";
    }

    static ColorMatrixColorFilter MakeGray()
    {
        var cm = new ColorMatrix();
        cm.SetSaturation(0);
        return new ColorMatrixColorFilter(cm);
    }

    sealed class SquareImageView(Context context) : ImageView(context)
    {
        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            base.OnMeasure(widthMeasureSpec, widthMeasureSpec);
            SetMeasuredDimension(MeasuredWidth, MeasuredWidth);
        }
    }
}

/// <summary>
/// Check locations for the MAP page, chosen from the current save rather than a picker.
/// Coordinates come from the desktop live-map data (patches/tracker/MapChecks.cs), whose
/// Relics and KeyItems arrays follow the integrated randomizer's RelicLocationId order
/// (LOC_SOULOFBAT..LOC_EYEOFVLAD, then LOC_GOLDRING..LOC_SPIKEBREAKER).
/// </summary>
internal static class CompanionChecks
{
    public enum Mode { Vanilla, Shuffled, ItemsOnly, External }

    // RelicLocationId values the integrated randomizer actually uses (Randomizer.SetupRelicChecks).
    // Skill of Wolf, Jewel of Open, Bat Card and the Vlad relics stay vanilla there.
    static readonly int[] ShuffledRelicLocs = [0, 1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 17, 19, 20, 21, 22];
    // Silver Ring and Spike Breaker spots (MapChecks.KeyItems is Gold Ring, Silver Ring, Holy Glasses, Spike Breaker).
    static readonly int[] ShuffledKeyItemLocs = [1, 3];

    static readonly Dictionary<Mode, (int X, int Y, int Castle)[]> _cache = new();

    public static Mode ModeFor(int preset) =>
        preset == (int)PresetId.None ? Mode.Vanilla
        : preset != (int)PresetId.Integrated ? Mode.External
        : Randomizer.RandomizeRelics ? Mode.Shuffled : Mode.ItemsOnly;

    public static string Label(Mode mode) => mode switch
    {
        Mode.Shuffled => "Shuffled relic spots",
        Mode.ItemsOnly => "Relics not shuffled",
        Mode.External => "Relic and key spots",
        _ => "Relic spots",
    };

    /// <summary>Cell coordinates; castle is 0 (normal) or 1 (inverted), matching CompanionSnapshot.Castle.</summary>
    public static (int X, int Y, int Castle)[] For(Mode mode)
    {
        if (_cache.TryGetValue(mode, out var cached)) return cached;
        var list = new List<(int, int, int)>();
        var seen = new HashSet<int>();
        void Add((int X, int Y, int C) p)
        {
            // Same pixel-to-cell conversion as MapOverlayPanel.AddCheck.
            int x = p.X / 5, y = (p.Y + 15) / 5;
            if (x < 0 || x >= 64 || y < 0 || y >= 64) return;
            if (seen.Add((p.C << 12) | (y << 6) | x)) list.Add((x, y, p.C - 1));
        }
        switch (mode)
        {
            case Mode.Shuffled:
                foreach (int i in ShuffledRelicLocs) Add(MapChecks.Relics[i]);
                foreach (int i in ShuffledKeyItemLocs) Add(MapChecks.KeyItems[i]);
                // Crystal Cloak and Mormegil: the two normal-castle Guarded spots. The
                // inverted-castle Guarded spots also include the unused Trio location and
                // cannot be told apart, so Dark Blade and Ring of Arcana are left off.
                foreach (var g in MapChecks.Guarded) if (g.C == 1) Add(g);
                break;
            case Mode.External:
                foreach (var r in MapChecks.Relics) Add(r);
                foreach (var k in MapChecks.KeyItems) Add(k);
                foreach (var g in MapChecks.Guarded) Add(g);
                break;
            case Mode.Vanilla:
                foreach (var r in MapChecks.Relics) Add(r);
                break;
        }
        return _cache[mode] = list.ToArray();
    }
}
