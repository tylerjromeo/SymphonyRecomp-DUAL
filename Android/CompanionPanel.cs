using System;
using System.Collections.Generic;
using System.Linq;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using Sotn;
using Button = Android.Widget.Button;

namespace RecompOne.SoTN.Android;

internal sealed class CompanionPanel : LinearLayout
{
    private readonly TextView _status, _inventory, _description;
    private readonly ExplorationView _map;
    private readonly ScrollView _scroll;
    private readonly LinearLayout _equipmentRows;
    private readonly TextView _actionStatus;
    private readonly Button _confirm;
    private readonly Button _original, _mapTab, _equipmentTab, _relicsTab, _trackerTab;
    private readonly LinearLayout _mapContent, _inventoryContent;
    private readonly TrackerPage _trackerPage;
    private enum PanelPage { Map, Equipment, Relics, Tracker }
    private PanelPage _page;
    private bool _choosing;
    private sealed record BrowseSelection(int Slot, int Id, string Name, bool Relic = false, bool WasActive = false);
    private BrowseSelection? _selection;
    private bool _changing;
    private string? _renderedInventory;
    private readonly Action _tick;
    private long _revision = -1;
    private bool _attached;

    public CompanionPanel(Context context) : base(context)
    {
        Orientation = Orientation.Vertical;
        Background = SotnCompanionSkin.Frame(context, SotnSurface.Panel);
        int pad = (int)(12 * (Resources?.DisplayMetrics?.Density ?? 1));
        SetPadding(pad, pad, pad, pad);
        _status = SotnCompanionSkin.Text(context, "", 12);
        _status.SetTextColor(SotnCompanionSkin.White);
        _status.Background = SotnCompanionSkin.Frame(context, SotnSurface.Inset);
        _status.SetSingleLine(true);
        _status.Ellipsize = TextUtils.TruncateAt.End;
        _status.SetPadding(pad, pad / 2, pad, pad / 2);
        _status.Gravity = GravityFlags.Center;
        AddView(_status, new LayoutParams(LayoutParams.MatchParent, LayoutParams.WrapContent) { BottomMargin = pad / 2 });
        var tabs = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        var mapTab = SotnCompanionSkin.Button(context, "MAP", SotnSurface.Tab);
        var inventoryTab = SotnCompanionSkin.Button(context, "EQUIPMENT", SotnSurface.Tab);
        var relicsTab = SotnCompanionSkin.Button(context, "RELICS", SotnSurface.Tab);
        var trackerTab = SotnCompanionSkin.Button(context, "TRACKER", SotnSurface.Tab);
        _mapTab = mapTab; _equipmentTab = inventoryTab; _relicsTab = relicsTab; _trackerTab = trackerTab;
        foreach (var tab in new[] { mapTab, inventoryTab, relicsTab, trackerTab })
        {
            tab.Gravity = GravityFlags.Center;
            tab.LetterSpacing = .035f;
            tab.Typeface = Typeface.Create("serif", TypefaceStyle.Bold);
        }
        mapTab.Selected = true;
        tabs.AddView(mapTab, new LayoutParams(0, LayoutParams.WrapContent, 1) { RightMargin = pad / 4 });
        tabs.AddView(inventoryTab, new LayoutParams(0, LayoutParams.WrapContent, 1) { LeftMargin = pad / 4 });
        tabs.AddView(relicsTab, new LayoutParams(0, LayoutParams.WrapContent, 1) { LeftMargin = pad / 4 });
        tabs.AddView(trackerTab, new LayoutParams(0, LayoutParams.WrapContent, 1) { LeftMargin = pad / 4 });
        AddView(tabs, new LayoutParams(LayoutParams.MatchParent, LayoutParams.WrapContent) { BottomMargin = pad / 2 });
        _map = new ExplorationView(context);
        _inventory = SotnCompanionSkin.Text(context, "", 14);
        _inventory.SetLineSpacing(pad / 3, 1);
        _inventory.SetPadding(pad / 2, pad / 2, pad / 2, pad);
        _scroll = new ScrollView(context) { Visibility = ViewStates.Gone };
        var inventoryContent = new LinearLayout(context) { Orientation = Orientation.Vertical };
        _inventoryContent = inventoryContent;
        inventoryContent.Visibility = ViewStates.Gone;
        var original = SotnCompanionSkin.Button(context, "Clear Selection");
        _original = original;
        original.Click += (_, _) => ResetSelection();
        var resume = SotnCompanionSkin.Button(context, "Return to Map");
        resume.Click += (_, _) => ShowPage(PanelPage.Map);
        AddPair(inventoryContent, original, resume);
        _actionStatus = SotnCompanionSkin.Text(context, "", 12, true);
        _actionStatus.SetPadding(pad / 3, pad / 3, pad / 3, pad / 3);
        _actionStatus.SetMaxLines(2);
        _actionStatus.Ellipsize = TextUtils.TruncateAt.End;
        inventoryContent.AddView(_actionStatus);
        _confirm = SotnCompanionSkin.Button(context, "Confirm Equipment");
        _confirm.Enabled = false;
        _confirm.Click += (_, _) => RequestChange();
        var back = SotnCompanionSkin.Button(context, "Cancel Selection");
        back.Click += (_, _) => ResetSelection();
        AddPair(inventoryContent, _confirm, back);
        _equipmentRows = new LinearLayout(context) { Orientation = Orientation.Vertical };
        _scroll.Visibility = ViewStates.Visible;
        _scroll.SetPadding(0, pad / 3, pad / 3, 0);
        _scroll.AddView(_equipmentRows);
        inventoryContent.AddView(_scroll, new LayoutParams(LayoutParams.MatchParent, 0, 1));
        _description = SotnCompanionSkin.Text(context, "Browse equipment while playing.\nOnly Equip opens the original menu and pauses.", 13);
        _description.SetMinLines(2);
        _description.SetPadding(pad, pad / 2, pad, pad / 2);
        _description.SetTextColor(SotnCompanionSkin.Muted);
        _description.Background = SotnCompanionSkin.Frame(context, SotnSurface.Inset);
        inventoryContent.AddView(_description);
        var mapContent = new LinearLayout(context) { Orientation = Orientation.Vertical };
        _mapContent = mapContent;
        var mapTools = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        var legend = SotnCompanionSkin.Text(context, "EXPLORED AREAS", 11, true);
        legend.Gravity = GravityFlags.CenterVertical;
        mapTools.AddView(legend, new LayoutParams(0, LayoutParams.MatchParent, 1));
        var zoom = SotnCompanionSkin.Button(context, "Full Map");
        zoom.Click += (_, _) => { _map.WholeCastle = !_map.WholeCastle; zoom.Text = _map.WholeCastle ? "Zoom to Route" : "Full Map"; _map.Invalidate(); };
        mapTools.AddView(zoom);
        mapContent.AddView(mapTools, new LayoutParams(LayoutParams.MatchParent, LayoutParams.WrapContent) { BottomMargin = pad / 2 });
        var mapFrame = new FrameLayout(context) { Background = SotnCompanionSkin.Frame(context, SotnSurface.Inset) };
        mapFrame.SetPadding(pad / 2, pad / 2, pad / 2, pad / 2);
        mapFrame.AddView(_map, new FrameLayout.LayoutParams(LayoutParams.MatchParent, LayoutParams.MatchParent));
        mapContent.AddView(mapFrame, new LayoutParams(LayoutParams.MatchParent, 0, 1));
        AddView(mapContent, new LayoutParams(LayoutParams.MatchParent, 0, 1));
        AddView(inventoryContent, new LayoutParams(LayoutParams.MatchParent, 0, 1));
        _trackerPage = new TrackerPage(context) { Visibility = ViewStates.Gone };
        AddView(_trackerPage, new LayoutParams(LayoutParams.MatchParent, 0, 1));
        mapTab.Click += (_, _) => ShowPage(PanelPage.Map);
        inventoryTab.Click += (_, _) => ShowPage(PanelPage.Equipment);
        relicsTab.Click += (_, _) => ShowPage(PanelPage.Relics);
        trackerTab.Click += (_, _) => ShowPage(PanelPage.Tracker);
        _tick = Tick;
    }

    private void ShowPage(PanelPage page)
    {
        _page = page;
        _mapTab.Selected = page == PanelPage.Map;
        _equipmentTab.Selected = page == PanelPage.Equipment;
        _relicsTab.Selected = page == PanelPage.Relics;
        _trackerTab.Selected = page == PanelPage.Tracker;
        _mapContent.Visibility = page == PanelPage.Map ? ViewStates.Visible : ViewStates.Gone;
        _inventoryContent.Visibility = page is PanelPage.Equipment or PanelPage.Relics ? ViewStates.Visible : ViewStates.Gone;
        _trackerPage.Visibility = page == PanelPage.Tracker ? ViewStates.Visible : ViewStates.Gone;
        if (page == PanelPage.Tracker) _trackerPage.Render(CompanionState.Latest);
        ResetSelection();
    }

    private void ResetSelection()
    {
        _choosing = false;
        _selection = null;
        _changing = false;
        bool relics = _page == PanelPage.Relics;
        _original.Text = "Clear Selection";
        _confirm.Text = relics ? "Toggle Relic" : "Equip";
        _confirm.Enabled = false;
        _description.Text = relics ? "Browse relics while playing.\nOnly Enable Relic or Disable Relic opens the original menu."
            : "Browse equipment while playing.\nOnly Equip opens the original menu and pauses.";
        RenderEquipment(CompanionState.Latest);
        _scroll.ScrollTo(0, 0);
        // This cancels only a pause owned by a lower-screen change. Merely
        // switching tabs never opens a native menu or closes a manual pause.
        CompanionEquipment.CancelChange();
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        _attached = true;
        Tick();
    }

    protected override void OnDetachedFromWindow()
    {
        _attached = false;
        RemoveCallbacks(_tick);
        if (_changing) CompanionEquipment.CancelChange();
        base.OnDetachedFromWindow();
    }

    private void Tick()
    {
        if (!_attached) return;
        var state = CompanionState.Latest;
        if (state.Revision != _revision)
        {
            _revision = state.Revision;
            _status.Text = state.Status;
            if (_renderedInventory != state.InventoryText)
            {
                _renderedInventory = state.InventoryText;
                if (!_choosing) RenderEquipment(state);
            }
            _map.Snapshot = state;
            _map.Invalidate();
            if (_page == PanelPage.Tracker) _trackerPage.Render(state);
        }
        var feedback = CompanionEquipment.Feedback;
        // Keep the current tab after a change, cancellation or manual START.
        if (_changing && !feedback.Busy && !feedback.CanConfirm)
        {
            _changing = false; _selection = null;
            _description.Text = feedback.Message;
        }
        if (!_changing && _selection != null && !SelectionAvailable(state))
        {
            _selection = null;
            _description.Text = "Selection changed or is no longer available. Select it again.";
        }
        if ((!state.Playing || !state.Alucard) && _choosing)
        {
            _choosing = false;
            RenderEquipment(state);
        }
        if (_actionStatus.Text != feedback.Message) _actionStatus.Text = feedback.Message;
        UpdateActions(state);
        PostDelayed(_tick, 200);
    }

    private bool SelectionAvailable(CompanionSnapshot state)
    {
        if (!state.Playing || !state.Alucard || _selection is not { } selection) return false;
        if (selection.Relic) return (state.Relics ?? []).Any(r => r.Id == selection.Id && r.Active == selection.WasActive);
        return CompanionEquipment.Compatible(selection.Slot, selection.Id) &&
            (selection.Id == CompanionEquipment.EmptyForSlot(selection.Slot) ||
             (state.Items ?? []).Any(i => i.Hand == (selection.Slot < 2) && i.Id == selection.Id && i.BagCount > 0));
    }

    private void UpdateActions(CompanionSnapshot state)
    {
        var feedback = CompanionEquipment.Feedback;
        bool relics = _page == PanelPage.Relics;
        _original.Text = _changing ? "Cancel Change" : "Clear Selection";
        _confirm.Text = _changing ? (relics ? "Confirm Toggle" : "Confirm Equipment")
            : _selection is { Relic: true } r ? (r.WasActive ? "Disable Relic" : "Enable Relic")
            : relics ? "Toggle Relic" : "Equip";
        _confirm.Enabled = _page != PanelPage.Map && state.Alucard && !feedback.Busy &&
            (_changing ? feedback.CanConfirm : !feedback.CanConfirm && SelectionAvailable(state));
        _confirm.Selected = _confirm.Enabled;
    }

    private void Select(BrowseSelection selection)
    {
        _selection = selection;
        _description.Text = selection.Relic
            ? $"Selected: {selection.Name} · {(selection.WasActive ? "ON" : "OFF")}\nReview here freely; Enable/Disable pauses for confirmation."
            : $"Selected: {selection.Name} · {SlotLabels[selection.Slot]}\nPress Equip to pause, review above and confirm or cancel.";
        UpdateActions(CompanionState.Latest);
    }

    private void RequestChange()
    {
        if (_changing) { CompanionEquipment.Confirm(); return; }
        if (!SelectionAvailable(CompanionState.Latest)) { ResetSelection(); return; }
        if (CompanionEquipment.Feedback.Busy || CompanionEquipment.Feedback.CanConfirm) return;
        var selection = _selection!;
        _changing = true;
        if (selection.Relic) CompanionEquipment.BeginRelicChange(selection.Id, selection.WasActive ? 1 : 0);
        else CompanionEquipment.BeginChange(selection.Slot, selection.Id);
        UpdateActions(CompanionState.Latest);
    }

    // Retail US menu labels slot0 as Right hand, despite the wrapper enum's name.
    private static readonly string[] SlotLabels = ["Right hand", "Left hand", "Head", "Armor", "Cloak", "Accessory 1", "Accessory 2"];
    private void RenderEquipment(CompanionSnapshot state)
    {
        _equipmentRows.RemoveAllViews();
        if (_page == PanelPage.Relics)
        {
            _equipmentRows.AddView(SotnCompanionSkin.Heading(Context, "OBTAINED RELICS"));
            var buttons = new List<Button>();
            foreach (var relic in state.Relics ?? [])
            {
                var button = SotnCompanionSkin.Button(Context, $"{relic.Name}\n{(relic.Active ? "ON" : "OFF")}", SotnSurface.Item);
                button.SetMinHeight(SotnCompanionSkin.Dp(Context, 64));
                button.Click += (_, _) =>
                {
                    if (_changing || CompanionEquipment.Feedback.Busy) return;
                    Select(new(-1, relic.Id, relic.Name, Relic: true, WasActive: relic.Active));
                };
                buttons.Add(button);
            }
            AddGrid(buttons);
            if (buttons.Count == 0) _equipmentRows.AddView(SotnCompanionSkin.Text(Context,
                state.Alucard ? "No relics obtained yet." : "Relics are available when playing as Alucard.", 14));
            return;
        }
        if (!state.Alucard || state.Equipment is not { Length: 7 })
        { _inventory.Text = state.InventoryText; _equipmentRows.AddView(_inventory); return; }
        _equipmentRows.AddView(SotnCompanionSkin.Heading(Context, "CURRENT EQUIPMENT"));
        var equipmentButtons = new List<Button>();
        for (int i = 0; i < 7; i++)
        {
            int slot = i, id = state.Equipment[i];
            string name = slot < 2 ? CompanionState.Name<HandItem>(id) : CompanionState.Name<BodyItem>(id);
            var button = ItemButton($"{SlotLabels[slot]}\n{name}", slot < 2, id);
            button.Selected = _selection is { Relic: false } selected && selected.Slot == slot;
            button.Click += (_, _) => ChooseForSlot(slot);
            equipmentButtons.Add(button);
        }
        AddGrid(equipmentButtons);
        var heading = SotnCompanionSkin.Heading(Context, "INVENTORY · AVAILABLE ITEMS");
        _equipmentRows.AddView(heading);
        var bagButtons = new List<Button>();
        foreach (var item in state.Items ?? [])
        {
            if (item.BagCount <= 0) continue;
            var button = ItemButton($"{item.Name}  ×{item.BagCount}", item.Hand, item.Id);
            button.Selected = _selection is { Relic: false } selectedItem && selectedItem.Id == item.Id && (selectedItem.Slot < 2) == item.Hand;
            button.Click += (_, _) => ChooseSlot(item);
            bagButtons.Add(button);
        }
        AddGrid(bagButtons);
        if (bagButtons.Count == 0) _equipmentRows.AddView(SotnCompanionSkin.Text(Context, "Inventory is empty.", 14));
        int spells = state.InventoryText.IndexOf("\nLEARNED SPELLS", StringComparison.Ordinal);
        _inventory.Text = spells >= 0 ? state.InventoryText[(spells + 1)..] : "";
        _equipmentRows.AddView(_inventory);
    }
    private static void AddPair(LinearLayout parent, View first, View? second)
    {
        int gap = SotnCompanionSkin.Dp(parent.Context, 3);
        var row = new LinearLayout(parent.Context) { Orientation = Orientation.Horizontal };
        row.AddView(first, new LayoutParams(0, LayoutParams.WrapContent, 1) { RightMargin = gap });
        row.AddView(second ?? new View(parent.Context), new LayoutParams(0, LayoutParams.WrapContent, 1) { LeftMargin = gap });
        parent.AddView(row, new LayoutParams(LayoutParams.MatchParent, LayoutParams.WrapContent) { BottomMargin = gap * 2 });
    }
    private void AddGrid(List<Button> buttons)
    {
        for (int i = 0; i < buttons.Count; i += 2)
            AddPair(_equipmentRows, buttons[i], i + 1 < buttons.Count ? buttons[i + 1] : null);
    }
    private readonly Dictionary<string, Bitmap> _icons = new();
    private readonly HashSet<string> _missingIcons = new();
    private Button ItemButton(string text, bool hand, int id)
    {
        var button = SotnCompanionSkin.Button(Context, text, SotnSurface.Item);
        button.SetMinHeight(SotnCompanionSkin.Dp(Context, 64));
        button.SetMinimumHeight(SotnCompanionSkin.Dp(Context, 64));
        button.SetMaxLines(2);
        button.Ellipsize = TextUtils.TruncateAt.End;
        int split = text.IndexOf('\n');
        if (split >= 0)
        {
            var styled = new SpannableString(text);
            styled.SetSpan(new RelativeSizeSpan(.78f), 0, split, SpanTypes.ExclusiveExclusive);
            styled.SetSpan(new ForegroundColorSpan(SotnCompanionSkin.Muted), 0, split, SpanTypes.ExclusiveExclusive);
            styled.SetSpan(new StyleSpan(TypefaceStyle.Bold), split + 1, text.Length, SpanTypes.ExclusiveExclusive);
            button.TextFormatted = styled;
        }
        string key = hand ? ((HandItem)id).ToString() : ((BodyItem)id).ToString();
        if (!_missingIcons.Contains(key) && !_icons.ContainsKey(key))
        {
            try
            {
                using var stream = Context.Assets!.Open($"tracker/{key}.png");
                var bitmap = BitmapFactory.DecodeStream(stream);
                if (bitmap != null) _icons.Add(key, bitmap); else _missingIcons.Add(key);
            }
            catch (Java.IO.FileNotFoundException) { _missingIcons.Add(key); }
            catch (System.IO.IOException) { _missingIcons.Add(key); }
        }
        if (_icons.TryGetValue(key, out var icon))
        {
            var drawable = new global::Android.Graphics.Drawables.BitmapDrawable(Resources, icon);
            drawable.SetFilterBitmap(false);
            int size = SotnCompanionSkin.Dp(Context, 30);
            drawable.SetBounds(0, 0, size, size);
            button.SetCompoundDrawables(drawable, null, null, null);
            button.CompoundDrawablePadding = SotnCompanionSkin.Dp(Context, 10);
        }
        return button;
    }
    private void ChooseForSlot(int slot)
    {
        if (_changing || CompanionEquipment.Feedback.Busy) return;
        var state = CompanionState.Latest;
        if (!state.Alucard) return;
        _description.Text = $"{SlotLabels[slot]} · select an item.\nBrowsing does not pause the game.";
        var choices = (state.Items ?? []).Where(i => i.BagCount > 0 && i.Hand == (slot < 2) && CompanionEquipment.Compatible(slot, i.Id)).ToArray();
        var names = new[] { "Unequip this slot" }.Concat(choices.Select(i => $"{i.Name} ×{i.BagCount}")).ToArray();
        ShowChoices(SlotLabels[slot], names, index => Select(new(slot,
            index == 0 ? CompanionEquipment.EmptyForSlot(slot) : choices[index - 1].Id,
            index == 0 ? "Unequip this slot" : choices[index - 1].Name)));
    }
    private void ChooseSlot(CompanionItem item)
    {
        if (_changing || CompanionEquipment.Feedback.Busy) return;
        _description.Text = $"{item.Name} · In inventory: {item.BagCount}\nChoose a slot. Browsing does not pause the game.";
        int[] slots = Enumerable.Range(0, 7).Where(s => (s < 2) == item.Hand && CompanionEquipment.Compatible(s, item.Id)).ToArray();
        if (slots.Length == 1) { Select(new(slots[0], item.Id, item.Name)); return; }
        ShowChoices($"Select slot for {item.Name}", slots.Select(s => SlotLabels[s]).ToArray(), index => Select(new(slots[index], item.Id, item.Name)));
    }
    private void ShowChoices(string title, string[] names, Action<int> choose)
    {
        _choosing = true;
        // Keep choices in the Presentation's own view tree. An ordinary AlertDialog
        // has application window type2, which is invalid for a presentation context2037.
        _equipmentRows.RemoveAllViews();
        var heading = SotnCompanionSkin.Heading(Context, title);
        _equipmentRows.AddView(heading);
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var button = SotnCompanionSkin.Button(Context, names[i]);
            button.Click += (_, _) =>
            {
                choose(index);
                _choosing = false;
                RenderEquipment(CompanionState.Latest);
                _scroll.SmoothScrollTo(0, 0);
            };
            _equipmentRows.AddView(button, new LayoutParams(LayoutParams.MatchParent, LayoutParams.WrapContent)
                { BottomMargin = SotnCompanionSkin.Dp(Context, 6) });
        }
        var cancel = SotnCompanionSkin.Button(Context, "Cancel Selection");
        cancel.Click += (_, _) => ResetSelection();
        _equipmentRows.AddView(cancel);
        _scroll.SmoothScrollTo(0, 0);
    }
}

internal sealed class ExplorationView(Context context) : View(context)
{
    public bool WholeCastle { get; set; }
    public CompanionSnapshot Snapshot { get; set; } = CompanionState.Latest;
    private readonly Paint _paint = new() { AntiAlias = false };
    private readonly Paint _artPaint = new() { AntiAlias = false, FilterBitmap = false };
    private readonly Rect _src = new();
    private readonly RectF _dst = new();
    private readonly Bitmap?[] _art = new Bitmap?[2];
    private readonly bool[] _artTried = new bool[2];
    private readonly global::Android.Graphics.Path _marker = new();

    private Bitmap? MapArt(int castle)
    {
        if (castle is < 0 or > 1) return null;
        if (_artTried[castle]) return _art[castle];
        _artTried[castle] = true;
        try
        {
            using var stream = Context!.Assets!.Open($"map/Castle{castle + 1}.png");
            _art[castle] = BitmapFactory.DecodeStream(stream);
        }
        catch (Java.IO.IOException) { }
        catch (System.IO.IOException) { }
        return _art[castle];
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var s = Snapshot;
        int count = 0, minX = 64, minY = 64, maxX = 0, maxY = 0;
        canvas.DrawColor(SotnCompanionSkin.Ink);
        // Fixed coordinates for both castles. No blueprint asset is drawn: unknown cells
        // stay black, including purchased-but-unvisited cells and undiscovered secrets.
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                if (CastleExploration.IsVisited(s.Exploration, s.Castle, x, y))
                { count++; minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
        int span = WholeCastle || count == 0 ? 64 : Math.Min(64, Math.Max(16, Math.Max(maxX - minX, maxY - minY) + 5));
        int originX = WholeCastle || count == 0 ? 0 : Math.Clamp((minX + maxX - span + 1) / 2, 0, 64 - span);
        int originY = WholeCastle || count == 0 ? 0 : Math.Clamp((minY + maxY - span + 1) / 2, 0, 64 - span);
        float density = Resources?.DisplayMetrics?.Density ?? 1;
        float footer = 30 * density, padding = 8 * density;
        float availableHeight = Math.Max(0, Height - footer);
        float size = Math.Max(0, Math.Min((Width - 2 * padding) / span, (availableHeight - 2 * padding) / span));
        float left = (Width - size * span) / 2 - originX * size;
        float top = (availableHeight - size * span) / 2 - originY * size;
        var art = MapArt(s.Castle);
        // Keep cells and check dots out of the footer when the zoomed view crops the castle.
        canvas.Save();
        canvas.ClipRect(0, 0, Width, availableHeight);
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                if (!CastleExploration.IsVisited(s.Exploration, s.Castle, x, y)) continue;
                _paint.Color = Color.Rgb(32, 56, 148);
                canvas.DrawRect(left + x * size, top + y * size,
                    left + (x + 1) * size, top + (y + 1) * size, _paint);
                // The castle map art (assets/map, 5 px per cell, rows offset by 15 px as in
                // the desktop map) has the walls with door gaps, red save rooms and
                // orange warp rooms. Reveal it cell by cell, as the in-game map does.
                if (art != null && y * 5 - 15 >= 0)
                {
                    _src.Set(x * 5, y * 5 - 15, x * 5 + 5, y * 5 - 10);
                    _dst.Set(left + x * size, top + y * size, left + (x + 1) * size, top + (y + 1) * size);
                    canvas.DrawBitmap(art, _src, _dst, _artPaint);
                    continue;
                }
                _paint.Color = Color.Rgb(173, 194, 249);
                _paint.StrokeWidth = 1;
                float l = left + x * size, t = top + y * size;
                if (!CastleExploration.IsVisited(s.Exploration, s.Castle, x - 1, y)) canvas.DrawLine(l, t, l, t + size, _paint);
                if (!CastleExploration.IsVisited(s.Exploration, s.Castle, x + 1, y)) canvas.DrawLine(l + size, t, l + size, t + size, _paint);
                if (!CastleExploration.IsVisited(s.Exploration, s.Castle, x, y - 1)) canvas.DrawLine(l, t, l + size, t, _paint);
                if (!CastleExploration.IsVisited(s.Exploration, s.Castle, x, y + 1)) canvas.DrawLine(l, t + size, l + size, t + size, _paint);
            }
        // Check locations: like the desktop live map, a check counts as done once its
        // map cell has been visited (not when the item itself was picked up).
        int checksTotal = 0, checksDone = 0;
        float dot = Math.Max(2.5f * density, size * .32f);
        var checkMode = CompanionChecks.ModeFor(s.RandoPreset);
        foreach (var (cx0, cy0, castle) in CompanionChecks.For(checkMode))
        {
            if (castle != s.Castle) continue;
            checksTotal++;
            bool done = CastleExploration.IsVisited(s.Exploration, s.Castle, cx0, cy0);
            if (done) checksDone++;
            float ccx = left + (cx0 + .5f) * size, ccy = top + (cy0 + .5f) * size;
            _paint.SetStyle(Paint.Style.Fill);
            _paint.Color = done ? Color.Argb(150, 40, 150, 70) : Color.Argb(170, 0, 0, 0);
            canvas.DrawCircle(ccx, ccy, dot, _paint);
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.StrokeWidth = Math.Max(1, density);
            _paint.Color = done ? Color.Rgb(90, 220, 120) : Color.Rgb(255, 120, 90);
            canvas.DrawCircle(ccx, ccy, dot, _paint);
        }
        _paint.SetStyle(Paint.Style.Fill);
        if (s.X >= 0 && s.Y >= 0)
        {
            float cx = left + (s.X + .5f) * size, cy = top + (s.Y + .5f) * size;
            float radius = Math.Max(2 * density, size * .28f);
            _marker.Reset();
            _marker.MoveTo(cx, cy - radius);
            _marker.LineTo(cx + radius, cy);
            _marker.LineTo(cx, cy + radius);
            _marker.LineTo(cx - radius, cy);
            _marker.Close();
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.StrokeWidth = 2 * density;
            _paint.Color = Color.Black;
            canvas.DrawPath(_marker, _paint);
            _paint.SetStyle(Paint.Style.Fill);
            _paint.Color = SotnCompanionSkin.Gold;
            canvas.DrawPath(_marker, _paint);
        }
        canvas.Restore();
        _paint.Color = Color.Rgb(43, 57, 91);
        _paint.StrokeWidth = density;
        canvas.DrawLine(8 * density, Height - footer, Width - 8 * density, Height - footer, _paint);
        _paint.Color = SotnCompanionSkin.Muted;
        _paint.SetTypeface(Typeface.Monospace);
        _paint.TextSize = 12 * (Resources?.DisplayMetrics?.ScaledDensity ?? 1);
        canvas.DrawText(count == 0 ? "No areas explored yet"
            : checksTotal == 0 ? $"{count} cells · {CompanionChecks.Label(checkMode)}"
            : $"{count} cells · {CompanionChecks.Label(checkMode)} {checksDone}/{checksTotal}", 8 * density, Height - 10 * density, _paint);
        ContentDescription = $"Map of {(s.Castle == 0 ? "normal castle" : "inverted castle")}: {count} explored cells";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _paint.Dispose(); _marker.Dispose(); }
        base.Dispose(disposing);
    }
}
