using System.Drawing.Drawing2D;
using System.Text.Json;

namespace KeyTip;

public sealed partial class OverlayForm
{
    private readonly Dictionary<string, Rectangle> _headerHits = [];
    private readonly List<(string Key, Rectangle Rect)> _keyHits = [];
    private readonly Stack<string> _undo = [], _redo = [];
    private ContextMenuStrip? _modifierMenu, _moreMenu;
    private readonly ComboBox _layoutCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
    private readonly System.Windows.Forms.Timer _followTimer = new() { Interval = 60 };
    private string _modifier = "全部", _layout = "標準 100%", _lastSnapshot = "";
    private bool _refreshingProfiles, _restoring, _follow, _practice, _showAll = true;
    private int _layer;
    private string _practiceMessage = "";
    private ShortcutItem? _practiceTarget;
    private static readonly string[] ModifierNames = ["預設", "Ctrl", "Shift", "Alt", "Meta"];
    private static readonly Color[] CategoryColors = [Color.MediumSeaGreen, Color.CornflowerBlue, Color.MediumPurple, Color.Coral, Color.Goldenrod, Color.DeepSkyBlue];

    private void InitializeManager()
    {
        _keyboardAddHitTarget.Visible = false;
        _search.PlaceholderText = "搜尋操作名、分類或按鍵…";
        _search.TextChanged += (_, _) => _listScroll = 0;
        _presetCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = keyBg, ForeColor = ForeColor, Font = Font };
        _presetCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_refreshingProfiles) return;
            var name = _presetCombo.SelectedItem?.ToString();
            if (name == null) return;
            if (name == "+ 新增軟體…") { AddProfile(); RefreshProfiles(); return; }
            SwitchProfile(name);
        };
        Controls.Add(_presetCombo); RefreshProfiles();
        _layoutCombo.Items.AddRange(["標準 100%", "TKL 80%", "精簡 60%", "NY43 (40%)"]);
        _layoutCombo.SelectedIndex = 0; _layoutCombo.BackColor = keyBg; _layoutCombo.ForeColor = ForeColor;
        _layoutCombo.SelectedIndexChanged += (_, _) => { _layout = _layoutCombo.Text; Invalidate(); };
        Controls.Add(_layoutCombo);
        _lastSnapshot = Snapshot();
        _followTimer.Tick += (_, _) =>
        {
            if (!_follow || !Visible || ContainsFocus && _search.Focused) return;
            var mods = CurrentModifiers();
            if (_modifier != mods) { _modifier = mods; _listScroll = 0; }
            Invalidate(_keyboardRect); Invalidate(new Rectangle(0, 100, ClientSize.Width, 45));
        };
        _followTimer.Start(); KeyPreview = true;
        FormClosed += (_, _) => { _followTimer.Dispose(); };
    }

    private void HeaderButton(Graphics g, string id, string text, Rectangle r, bool active = false, bool enabled = true)
    {
        _headerHits[id] = r;
        DrawBox(g, r, active ? Color.FromArgb(37, 91, 143) : keyBg, active ? Color.SteelBlue : line, 7);
        DrawCentered(g, text, r, 9, enabled ? (active ? Color.White : Color.Gainsboro) : Color.DimGray);
    }

    private void DrawManagerHeader(Graphics g, int pad, int width)
    {
        _headerHits.Clear();
        _presetCombo!.Bounds = new Rectangle(pad, 57, 180, 34);
        HeaderButton(g, "profile", "+", new Rectangle(pad + 190, 55, 38, 38), true);
        int right = pad + width;
        HeaderButton(g, "export", "▧ 匯出圖片", new Rectangle(right - 126, 55, 126, 38));
        HeaderButton(g, "more", "更多 ▾", new Rectangle(right - 220, 55, 84, 38));
        HeaderButton(g, "copy", "複製", new Rectangle(right - 286, 55, 56, 38));
        HeaderButton(g, "redo", "↪", new Rectangle(right - 334, 55, 38, 38), enabled: _redo.Count > 0);
        HeaderButton(g, "undo", "↶", new Rectangle(right - 382, 55, 38, 38), enabled: _undo.Count > 0);
        var search = new Rectangle(pad + 240, 55, width - 634, 38);
        DrawBox(g, search, surface, line, 7); _search.Bounds = new Rectangle(search.X + 10, search.Y + 8, search.Width - 20, 24);
        int x = pad;
        foreach (var mod in ModifierNames)
        {
            int count = _items.Count(i => i.Layer == _layer && ModifierOf(i.Keys) == (mod == "預設" ? "" : mod));
            HeaderButton(g, "mod:" + mod, $"{mod}  {count}", new Rectangle(x, 108, mod == "預設" ? 90 : 80, 33), _modifier == (mod == "預設" ? "" : mod));
            x += mod == "預設" ? 98 : 88;
        }
        HeaderButton(g, "combo", "+ 組合 / 修飾鍵", new Rectangle(x, 108, 150, 33), _modifier.Contains('+'));
        HeaderButton(g, "allmods", "全部修飾鍵", new Rectangle(x + 160, 108, 115, 33), _modifier == "全部");
        _layoutCombo.Bounds = new Rectangle(right - 184, 110, 184, 30);
        DrawText(g, "分類", 9, FontStyle.Regular, Color.Gray, pad, 167);
        x = pad + 44;
        foreach (var cat in ManagerCategories())
        {
            int w = Math.Max(62, TextRenderer.MeasureText(cat, Font).Width + 30);
            if (x + w > right - 120) break;
            _headerHits["cat:" + cat] = new Rectangle(x, 158, w, 32);
            using var brush = new SolidBrush(CategoryColor(cat)); g.FillEllipse(brush, x + 5, 169, 8, 8);
            DrawText(g, cat, 9, cat == _category ? FontStyle.Bold : FontStyle.Regular, cat == _category ? accent : Color.Silver, x + 18, 165);
            x += w;
        }
        DrawText(g, $"{Filtered().Count} 個快捷鍵", 9, FontStyle.Regular, Color.Gray, right - 112, 165);
        _saveRect = _hotkeyRect = _addRect = _addMouseRect = _keyboardTabRect = _mouseTabRect = Rectangle.Empty;
    }

    private void DrawKeyboardControls(Graphics g)
    {
        int x = _keyboardRect.X + 14, y = _keyboardRect.Y + 10;
        for (int layer = 0; layer < 3; layer++)
        {
            HeaderButton(g, "layer:" + layer, layer == 0 ? "基礎層" : $"L{layer}  {_items.Count(i => i.Layer == layer)}", new Rectangle(x, y, 78, 29), _layer == layer); x += 84;
        }
        HeaderButton(g, "add", "+ 快捷鍵", new Rectangle(x + 4, y, 95, 29));
        int right = _keyboardRect.Right - 14;
        HeaderButton(g, "showall", _showAll ? "全部列 ●" : "僅顯示已設定", new Rectangle(right - 115, y, 115, 29), _showAll);
        HeaderButton(g, "practice", _practice ? "結束練習" : "◎ 練習", new Rectangle(right - 218, y, 94, 29), _practice);
        HeaderButton(g, "follow", "實體鍵跟隨", new Rectangle(right - 346, y, 118, 29), _follow);
        if (_practice) DrawText(g, _practiceMessage, 10, FontStyle.Bold, accent, _keyboardRect.X + 18, _keyboardRect.Bottom - 29, _keyboardRect.Width - 30);
    }

    private string[] ManagerCategories() => new[] { "全部" }.Concat(_categories.Skip(1)).Concat(_items.Select(i => i.Category)).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().ToArray();
    private Color CategoryColor(string cat) { int index = Array.IndexOf(ManagerCategories(), cat); return CategoryColors[Math.Max(0, index) % CategoryColors.Length]; }
    private static string CanonicalKey(string key) => key.Trim().ToUpperInvariant() switch
    {
        "CONTROL" or "CONTROLKEY" or "LCTRL" or "RCTRL" => "Ctrl", "WIN" or "LWIN" or "RWIN" or "META" => "Meta",
        "SHIFTKEY" or "LSHIFT" or "RSHIFT" => "Shift", "MENU" or "LALT" or "RALT" => "Alt",
        "D0" => "0", "D1" => "1", "D2" => "2", "D3" => "3", "D4" => "4", "D5" => "5", "D6" => "6", "D7" => "7", "D8" => "8", "D9" => "9",
        "OEMCOMMA" => ",", "OEMPERIOD" => ".", "OEMQUESTION" => "/", "OEMPLUS" => "=", "OEMMINUS" => "-", "OEM1" => ";", "OEM7" => "'", "OEMOPENBRACKETS" => "[", "OEM6" => "]", "OEM5" => "\\", "OEMTILDE" => "`",
        "RETURN" => "Enter", "BACK" or "BKSP" => "Backspace", "SPACEBAR" => "Space", "CAPSLOCK" or "CAPITAL" => "Caps",
        "LEFT" => "←", "RIGHT" => "→", "UP" => "↑", "DOWN" => "↓", "ESCAPE" => "Esc", _ => key.Trim()
    };
    private static string ModifierOf(string keys) => string.Join('+', new[] { "Ctrl", "Shift", "Alt", "Meta" }.Where(m => keys.Split('+').Select(CanonicalKey).Contains(m, StringComparer.OrdinalIgnoreCase)));
    private static string BaseKey(string keys) => CanonicalKey(keys.Split('+').LastOrDefault() ?? "");
    private bool MatchesFilters(ShortcutItem i) => i.Layer == _layer && (_modifier == "全部" || ModifierOf(i.Keys).Equals(_modifier, StringComparison.OrdinalIgnoreCase)) && (_category == "全部" || i.Category == _category) && (string.IsNullOrWhiteSpace(_query) || (i.Command + " " + i.Category + " " + i.Keys + " " + i.Description).Contains(_query, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<(string Key, Rectangle Rect)> KeyboardKeys()
    {
        string[][] rows = _layout == "NY43 (40%)" ?
            [["Esc", "Q", "W", "E", "R", "F1", "F2", "F3", "I", "O", "P", "Backspace"], ["Tab", "A", "S", "D", "F", "G", "H", "J", "K", "L", "Enter"], ["Shift", "Z", "X", "C", "V", "B", "N", "M", ",", ".", "↑", "/"], ["Ctrl", "Meta", "Alt", "Space", "←", "↓", "→"]] :
            [["Esc", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12"], ["`", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "Backspace"], ["Tab", "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]", "\\"], ["Caps", "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'", "Enter"], ["Shift", "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "Shift"], ["Ctrl", "Meta", "Alt", "Space", "Alt", "Meta", "Ctrl", "←", "↑", "↓", "→"]];
        if (_layout == "精簡 60%") rows = rows.Skip(1).ToArray();
        bool numpad = _layout == "標準 100%", navigation = _layout == "TKL 80%";
        int available = _keyboardRect.Width - 30, mainWidth = (int)(available * (numpad ? .77 : navigation ? .85 : 1));
        int top = _keyboardRect.Y + 49, height = _keyboardRect.Height - 60 - (_practice ? 28 : 0), gap = 4;
        int kh = (height - gap * (rows.Length - 1)) / rows.Length;
        double Weight(string key) => key == "Space" ? 4 : key is "Shift" or "Backspace" or "Enter" ? 1.6 : 1;
        double units = rows.Max(row => row.Sum(Weight));
        double unit = (mainWidth - 14 * gap) / units;
        for (int r = 0; r < rows.Length; r++)
        {
            int x = _keyboardRect.X + 14;
            foreach (var key in rows[r]) { int w = (int)(unit * Weight(key)); yield return (key, new Rectangle(x, top + r * (kh + gap), w, kh)); x += w + gap; }
        }
        if (numpad || navigation)
        {
            string[][] side = numpad ? [["NumLock", "/", "*", "-"], ["Num7", "Num8", "Num9", "+"], ["Num4", "Num5", "Num6", "+"], ["Num1", "Num2", "Num3", "Enter"], ["Num0", ".", "Enter"]] : [["Insert", "Home", "PageUp"], ["Delete", "End", "PageDown"]];
            int columns = numpad ? 4 : 3, sx = _keyboardRect.X + mainWidth + 20, sw = (available - mainWidth - 12) / columns;
            for (int r = 0; r < side.Length; r++) for (int c = 0; c < side[r].Length; c++) yield return (side[r][c], new Rectangle(sx + c * sw, top + r * (kh + gap), sw - gap, kh));
        }
    }

    private void DrawMappedKey(Graphics g, string key, Rectangle rect)
    {
        var mapped = Filtered().Where(i => BaseKey(i.Keys).Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!_showAll && mapped.Count == 0) return;
        bool selected = mapped.Contains(_selected!); var color = mapped.Count > 0 ? CategoryColor(mapped[0].Category) : line;
        bool pressed = _follow && (GetAsyncKeyState(KeyCode(key)) & 0x8000) != 0;
        DrawBox(g, rect, selected || pressed ? Color.FromArgb(45, 82, 99) : mapped.Count > 0 ? Color.FromArgb(32, color.R / 3 + 25, color.B / 3 + 25) : keyBg, selected || pressed ? accent : color, 5);
        DrawSingleLine(g, key == "Meta" ? "Win" : key.StartsWith("Num") && key != "NumLock" ? key[3..] : key, new Rectangle(rect.X + 5, rect.Y + 1, rect.Width - 8, 17), 8, FontStyle.Regular, mapped.Count > 0 ? color : Color.Silver);
        if (!_practice && mapped.Count > 0 && rect.Height > 31) DrawSingleLine(g, mapped[0].Command + (mapped.Count > 1 ? $" +{mapped.Count - 1}" : ""), new Rectangle(rect.X + 4, rect.Y + 17, rect.Width - 8, rect.Height - 18), 8, FontStyle.Bold, Color.WhiteSmoke);
    }
    private static int KeyCode(string key) { var value = key switch { "Meta" => "LWin", "Ctrl" => "ControlKey", "Shift" => "ShiftKey", "Alt" => "Menu", "Space" => "Space", "←" => "Left", "↑" => "Up", "↓" => "Down", "→" => "Right", "Caps" => "Capital", "Esc" => "Escape", "Backspace" => "Back", _ => key }; return Enum.TryParse<Keys>(value, true, out var code) ? (int)code : 0; }
    private static string CurrentModifiers() => string.Join('+', new[] { ("Ctrl", 0x11), ("Shift", 0x10), ("Alt", 0x12), ("Meta", 0x5B) }.Where(k => (GetAsyncKeyState(k.Item2) & 0x8000) != 0 || k.Item1 == "Meta" && (GetAsyncKeyState(0x5C) & 0x8000) != 0).Select(k => k.Item1));

    private bool HandleManagerClick(Point point)
    {
        var id = _headerHits.FirstOrDefault(h => h.Value.Contains(point)).Key;
        if (id == null) return false;
        if (id.StartsWith("mod:")) { _modifier = id[4..] == "預設" ? "" : id[4..]; _follow = false; }
        else if (id.StartsWith("cat:")) _category = id[4..];
        else if (id.StartsWith("layer:")) { _layer = int.Parse(id[6..]); _selected = null; }
        else switch (id)
        {
            case "profile": AddProfile(); RefreshProfiles(); break;
            case "add": EditItem(null); break;
            case "allmods": _modifier = "全部"; _follow = false; break;
            case "combo": ShowModifiers(point); break;
            case "undo": RestoreHistory(_undo, _redo); break;
            case "redo": RestoreHistory(_redo, _undo); break;
            case "copy": DuplicateProfile(); break;
            case "export": ExportImage(); break;
            case "more": ShowMore(point); break;
            case "follow": _follow = !_follow; break;
            case "showall": _showAll = !_showAll; break;
            case "practice": _practice = !_practice; _follow = false; NextPractice(); Focus(); break;
        }
        _listScroll = 0; Invalidate(); return true;
    }
    private void ShowModifiers(Point point)
    {
        if (_modifierMenu != null) { _modifierMenu.Show(this, point); return; }
        var menu = _modifierMenu = new ContextMenuStrip();
        for (int mask = 1; mask < 16; mask++) { string combo = string.Join('+', ModifierNames.Skip(1).Where((_, i) => (mask & (1 << i)) != 0)); menu.Items.Add(combo, null, (_, _) => { _modifier = combo; _follow = false; _listScroll = 0; Invalidate(); }); }
        // Keep the menu alive through WinForms mouse/click processing and reuse it.
        menu.Show(this, point);
    }
    private void ShowMore(Point point)
    {
        if (_moreMenu != null) { _moreMenu.Show(this, point); return; }
        var menu = _moreMenu = new ContextMenuStrip();
        menu.Items.Add("新增快捷鍵", null, (_, _) => EditItem(null));
        menu.Items.Add("滑鼠快捷鍵管理器", null, (_, _) => { using var f = new MouseManagerForm(_items, SaveItems); f.ShowDialog(this); Invalidate(); });
        menu.Items.Add("匯入 JSON 至目前軟體", null, (_, _) => ImportJson());
        menu.Items.Add("匯出目前軟體 JSON", null, (_, _) => ExportJson());
        menu.Items.Add("儲存變更", null, (_, _) => SaveItems());
        menu.Items.Add("開啟快捷鍵總覽", null, (_, _) => ShowOverview());
        // Keep the menu alive through WinForms mouse/click processing and reuse it.
        menu.Show(this, point);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _modifierMenu?.Dispose();
            _moreMenu?.Dispose();
            _followTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private string Snapshot() => JsonSerializer.Serialize(new ShortcutData { Preset = _preset, Items = _items, Profiles = _profiles, Mode = _mode, ShowAllHotkey = _showAllHotkey });
    private void TrackHistory() { if (_restoring) return; var snapshot = Snapshot(); if (snapshot == _lastSnapshot) return; if (_lastSnapshot.Length > 0) _undo.Push(_lastSnapshot); _redo.Clear(); _lastSnapshot = snapshot; }
    private void RestoreHistory(Stack<string> source, Stack<string> destination)
    {
        if (source.Count == 0) return;
        destination.Push(Snapshot()); var snapshot = source.Pop(); var data = JsonSerializer.Deserialize<ShortcutData>(snapshot)!;
        _restoring = true;
        try { _preset = data.Preset; _items.Clear(); _items.AddRange(data.Items); _profiles.Clear(); _profiles.AddRange(data.Profiles); _activeProfile = _profiles.FirstOrDefault(p => p.Name == _preset); _mode = data.Mode; _showAllHotkey = data.ShowAllHotkey; _selected = null; SaveItems(); RefreshProfiles(); _lastSnapshot = Snapshot(); }
        finally { _restoring = false; }
    }
    private void DuplicateProfile()
    {
        string name = _preset + " 副本"; int suffix = 2; while (_profiles.Any(p => p.Name == name)) name = _preset + " 副本 " + suffix++;
        var copy = JsonSerializer.Deserialize<List<ShortcutItem>>(JsonSerializer.Serialize(_items))!;
        _activeProfile = new SoftwareProfile { Name = name, WindowKeyword = _activeProfile?.WindowKeyword ?? "", Items = copy }; _profiles.Add(_activeProfile); _preset = name; _items.Clear(); _items.AddRange(copy); SaveItems(); RefreshProfiles();
    }
    private void ExportImage()
    {
        using var dialog = new SaveFileDialog { Filter = "PNG 圖片|*.png", FileName = "KeyTip-keyboard.png" }; if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { using var full = new Bitmap(ClientSize.Width, ClientSize.Height); DrawToBitmap(full, ClientRectangle); using var image = full.Clone(new Rectangle(16, 45, ClientSize.Width - 32, _keyboardRect.Bottom - 33), full.PixelFormat); image.Save(dialog.FileName, System.Drawing.Imaging.ImageFormat.Png); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "匯出失敗"); }
    }
    private void ExportJson()
    {
        using var dialog = new SaveFileDialog { Filter = "快捷鍵 JSON|*.json", FileName = "KeyTip-shortcuts.json" }; if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(new ShortcutData { Preset = _preset, Items = _items }, new JsonSerializerOptions { WriteIndented = true })); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "匯出失敗"); }
    }
    private void ImportJson()
    {
        using var dialog = new OpenFileDialog { Filter = "快捷鍵 JSON|*.json" }; if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var data = JsonSerializer.Deserialize<ShortcutData>(File.ReadAllText(dialog.FileName));
            if (data?.Items == null || data.Items.Any(i => i == null || string.IsNullOrWhiteSpace(i.Command) || string.IsNullOrWhiteSpace(i.Keys) || i.Layer < 0 || i.Layer > 2)) throw new InvalidDataException("檔案包含無效的快捷鍵資料。");
            _items.AddRange(data.Items); SaveItems(); Invalidate();
        } catch (Exception ex) { MessageBox.Show(this, ex.Message, "匯入失敗"); }
    }
    private void NextPractice() { var candidates = Filtered(); _practiceTarget = candidates.Count == 0 ? null : candidates[Random.Shared.Next(candidates.Count)]; _practiceMessage = _practiceTarget == null ? "目前篩選沒有可練習的快捷鍵。" : "請按下：" + _practiceTarget.Command; }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!_practice) return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == Keys.Escape) { _practice = false; Invalidate(); return true; }
        var key = keyData & Keys.KeyCode;
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return true;
        string mods = string.Join('+', new[] { ("Ctrl", Keys.Control), ("Shift", Keys.Shift), ("Alt", Keys.Alt) }.Where(m => (keyData & m.Item2) != 0).Select(m => m.Item1));
        if ((GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0) mods = string.Join('+', new[] { mods, "Meta" }.Where(x => x.Length > 0));
        bool correct = _practiceTarget != null && ModifierOf(_practiceTarget.Keys) == mods && BaseKey(_practiceTarget.Keys).Equals(CanonicalKey(key.ToString()), StringComparison.OrdinalIgnoreCase);
        if (correct) { NextPractice(); _practiceMessage = "✓ 正確！ " + _practiceMessage; } else _practiceMessage = "再試一次：" + (_practiceTarget?.Command ?? "請先新增快捷鍵");
        Invalidate(); return true;
    }
}
