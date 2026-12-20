using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace KeyTip;

internal static class AppIcon
{
    public static Icon Load() { using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("KeyTip.KeyTip.ico") ?? throw new InvalidOperationException("Embedded application icon is missing."); return new Icon(stream); }
}

public sealed class AppSettings
{
    public int autostart { get; set; }
    public int show { get; set; } = 1;
    [System.Text.Json.Serialization.JsonPropertyName("multi-process")]
    public int multiProcess { get; set; }
    public string keytip { get; set; } = "ctrl+alt+h";
    public static AppSettings Load() { var path = Path.Combine(AppContext.BaseDirectory, "settings.json"); try { if (File.Exists(path)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new(); } catch { } return new(); }
    public static void ApplyAutostart(int enabled) { try { using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true); if (key == null) return; if (enabled == 1) key.SetValue("KeyTip", $"\"{Environment.ProcessPath}\""); else key.DeleteValue("KeyTip", false); } catch { } }
}

public sealed class ShortcutItem
{
    public string Category { get; set; } = "一般";
    public string Command { get; set; } = "";
    public string Keys { get; set; } = "";
    public string Description { get; set; } = "";
}

public sealed class ShortcutData
{
    public string Preset { get; set; } = "目前軟體";
    public string ShowAllHotkey { get; set; } = "CapsLock + K";
    public string Mode { get; set; } = "鍵盤";
    public List<ShortcutItem> Items { get; set; } = [];
    public List<SoftwareProfile> Profiles { get; set; } = [];
}

public sealed class SoftwareProfile { public string Name { get; set; } = ""; public string WindowKeyword { get; set; } = ""; public List<ShortcutItem> Items { get; set; } = []; }

public sealed class OverlayForm : Form
{
    private readonly string _dataFile = Path.Combine(AppContext.BaseDirectory, "shortcuts.json");
    private readonly List<ShortcutItem> _items = [];
    private readonly string[] _categories = ["全部", "系統", "檔案", "視窗", "文字編輯", "瀏覽器", "一般"];
    private readonly TextBox _search = new() { BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(19, 22, 24), ForeColor = Color.Gainsboro, Font = new Font("Microsoft JhengHei UI", 11), PlaceholderText = "搜尋命令名稱或快捷鍵" };
    private string _category = "全部", _query = "", _preset = "Windows", _showAllHotkey = "Ctrl + Alt + K", _mode = "鍵盤";
    private ShortcutItem? _selected;
    private int _listScroll;
    private int _detailScroll;
    private Rectangle _listRect, _detailRect, _keyboardRect, _addRect, _editRect, _deleteRect, _saveRect, _minRect, _maxRect, _closeRect, _hotkeyRect;
    private Point _mousePoint = new(-1, -1);
    private readonly Color bg = Color.FromArgb(24, 27, 29), surface = Color.FromArgb(17, 20, 21), keyBg = Color.FromArgb(32, 36, 38), line = Color.FromArgb(44, 49, 52), accent = Color.FromArgb(73, 220, 185);
    private const int OverviewHotkeyId = 0x5A31, ManagerHotkeyId = 0x5A32, ModControl = 0x0002, ModAlt = 0x0001, ModShift = 0x0004, ModWin = 0x0008;
    private string _managerHotkey = "Ctrl + Alt + H";
    private bool _initialVisibilityHandled;
    private readonly bool _startHidden;
    private ShortcutOverviewForm? _overview;
    private LowLevelKeyboardProc? _keyboardHookProc;
    private IntPtr _keyboardHook;
    private ComboBox? _presetCombo;
    private readonly List<SoftwareProfile> _profiles = [];
    private SoftwareProfile? _activeProfile;
    private Rectangle _keyboardTabRect, _mouseTabRect, _addMouseRect, _hideHotspotRect;
    private readonly Label _keyboardAddHitTarget = new() { BackColor = Color.Transparent, AutoSize = false, TabStop = false };

    public OverlayForm(AppSettings settings)
    {
        Text = "KeyTip"; Icon = AppIcon.Load(); StartPosition = FormStartPosition.CenterScreen; MinimumSize = new Size(1100, 780); Size = new Size(1500, 980); FormBorderStyle = FormBorderStyle.None; Padding = new Padding(1);
        BackColor = bg; ForeColor = Color.Gainsboro; Font = new Font("Microsoft JhengHei UI", 10); DoubleBuffered = true;
        _startHidden = settings.show == 0; LoadItems(); if (!string.IsNullOrWhiteSpace(settings.keytip)) _managerHotkey = NormalizeHotkey(settings.keytip); _showAllHotkey = "Win + K"; _search.TextChanged += (_, _) => { _query = _search.Text; Invalidate(); }; Controls.Add(_search); _keyboardAddHitTarget.Click += (_, _) => { _mode = "鍵盤"; EditItem(null); }; Controls.Add(_keyboardAddHitTarget);
    }
    protected override void SetVisibleCore(bool value) { if (!_initialVisibilityHandled && value) { _initialVisibilityHandled = true; if (_startHidden) value = false; } base.SetVisibleCore(value); }
    private static string NormalizeHotkey(string value) => string.Join(" + ", value.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(p => p.Equals("ctrl", StringComparison.OrdinalIgnoreCase) ? "Ctrl" : p.Equals("alt", StringComparison.OrdinalIgnoreCase) ? "Alt" : p.Equals("shift", StringComparison.OrdinalIgnoreCase) ? "Shift" : p.Equals("win", StringComparison.OrdinalIgnoreCase) ? "Win" : p.ToUpperInvariant()));
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); RegisterHotkey(_managerHotkey, ManagerHotkeyId); _keyboardHookProc = KeyboardHookCallback; _keyboardHook = SetWindowsHookEx(13, _keyboardHookProc, GetModuleHandle(null), 0); }
    protected override void OnHandleDestroyed(EventArgs e) { UnregisterHotKey(Handle, OverviewHotkeyId); UnregisterHotKey(Handle, ManagerHotkeyId); if (_keyboardHook != IntPtr.Zero) { UnhookWindowsHookEx(_keyboardHook); _keyboardHook = IntPtr.Zero; } base.OnHandleDestroyed(e); }
    protected override void WndProc(ref Message m) { if (m.Msg == 0x0312) { if (m.WParam.ToInt32() == ManagerHotkeyId) { Show(); WindowState = FormWindowState.Normal; Activate(); } else if (m.WParam.ToInt32() == OverviewHotkeyId) ShowOverview(); } base.WndProc(ref m); }
    private void RegisterHotkey(string hotkey, int id)
    {
        var parts = hotkey.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries); uint mods = 0; Keys key = Keys.None;
        foreach (var p in parts) { if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || p.Equals("Control", StringComparison.OrdinalIgnoreCase)) mods |= ModControl; else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) mods |= ModAlt; else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) mods |= ModShift; else if (p.Equals("Win", StringComparison.OrdinalIgnoreCase)) mods |= ModWin; else if (Enum.TryParse<Keys>(p, true, out var parsed)) key = parsed; }
        if (key == Keys.None && parts.Length == 1) key = parts[0].ToUpperInvariant() switch { "WIN" => Keys.LWin, "CTRL" => Keys.ControlKey, "ALT" => Keys.Menu, "SHIFT" => Keys.ShiftKey, "CAPSLOCK" => Keys.CapsLock, _ => Keys.None };
        if (key != Keys.None) RegisterHotKey(Handle, id, mods, (uint)key);
    }
    private IntPtr KeyboardHookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && wParam.ToInt32() is 0x0100 or 0x0104)
        {
            var data = Marshal.PtrToStructure<LowLevelKeyboardData>(lParam);
            bool winPressed = (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;
            if (data.VirtualKey == (uint)Keys.K && winPressed) { if (IsHandleCreated) BeginInvoke((Action)ShowOverview); return (IntPtr)1; }
        }
        return CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }
    private void ShowOverview() { var title = GetForegroundTitle(); var profile = _profiles.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.WindowKeyword) && title.Contains(p.WindowKeyword, StringComparison.OrdinalIgnoreCase)); var shown = profile?.Items ?? (_activeProfile?.Items ?? _items); var screen = Screen.FromPoint(Cursor.Position); if (_overview == null || _overview.IsDisposed) _overview = new ShortcutOverviewForm(_dataFile, _showAllHotkey); _overview.LoadItems(shown, profile?.Name ?? _activeProfile?.Name ?? "目前軟體", _showAllHotkey); _overview.StartPosition = FormStartPosition.Manual; _overview.WindowState = FormWindowState.Normal; var area = screen.WorkingArea; _overview.Location = new Point(area.Left + (area.Width - _overview.Width) / 2, area.Top + (area.Height - _overview.Height) / 2); _overview.Show(); _overview.Activate(); }
    private static string GetForegroundTitle() { var h = GetForegroundWindow(); var b = new System.Text.StringBuilder(512); _ = GetWindowText(h, b, b.Capacity); return b.ToString(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(bg); int pad = 30, width = ClientSize.Width - pad * 2;
        using (var frame = new Pen(line)) g.DrawRectangle(frame, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        DrawCentered(g, "鍵盤快捷鍵", new Rectangle(ClientSize.Width / 2 - 90, 5, 180, 30), 13, Color.WhiteSmoke);
        _minRect = new Rectangle(ClientSize.Width - 138, 0, 46, 38); _maxRect = new Rectangle(ClientSize.Width - 92, 0, 46, 38); _closeRect = new Rectangle(ClientSize.Width - 46, 0, 46, 38);
        _hideHotspotRect = new Rectangle(ClientSize.Width - 184, 0, 46, 38);
        DrawTitleButton(g, _hideHotspotRect, "—", _hideHotspotRect.Contains(_mousePoint) ? Color.FromArgb(66, 72, 75) : bg);
        DrawTitleButton(g, _minRect, "—", _minRect.Contains(_mousePoint) ? Color.FromArgb(66, 72, 75) : bg); DrawTitleButton(g, _maxRect, WindowState == FormWindowState.Maximized ? "❐" : "□", _maxRect.Contains(_mousePoint) ? Color.FromArgb(66, 72, 75) : bg); DrawTitleButton(g, _closeRect, "×", _closeRect.Contains(_mousePoint) ? Color.FromArgb(170, 55, 55) : bg);
        DrawText(g, "鍵盤快捷鍵", 22, FontStyle.Bold, Color.WhiteSmoke, pad, 20); DrawText(g, "目前的預設", 10, FontStyle.Regular, Color.Silver, pad, 76);
        _keyboardTabRect = new Rectangle(ClientSize.Width - 285, 68, 112, 38); _mouseTabRect = new Rectangle(ClientSize.Width - 165, 68, 112, 38); DrawBox(g, _keyboardTabRect, _mode == "鍵盤" ? Color.FromArgb(45, 72, 66) : keyBg, line, 8); DrawCentered(g, "鍵盤", _keyboardTabRect, 10, _mode == "鍵盤" ? accent : Color.Silver); DrawBox(g, _mouseTabRect, _mode == "滑鼠" ? Color.FromArgb(45, 72, 66) : keyBg, line, 8); DrawCentered(g, "滑鼠", _mouseTabRect, 10, _mode == "滑鼠" ? accent : Color.Silver);
        var presetRect = new Rectangle(pad + 125, 68, 230, 38); DrawBox(g, presetRect, keyBg, line, 8); if (_presetCombo == null) { _presetCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = keyBg, ForeColor = Color.Gainsboro, Font = new Font("Microsoft JhengHei UI", 10) }; _presetCombo.SelectedIndexChanged += (_, _) => { var selected = _presetCombo.SelectedItem?.ToString() ?? "目前軟體"; if (selected == "+ 新增軟體…") { AddProfile(); RefreshProfiles(); return; } _preset = selected; _activeProfile = _profiles.FirstOrDefault(p => p.Name == selected); _items.Clear(); if (_activeProfile != null) _items.AddRange(_activeProfile.Items); else if (selected == "Windows") LoadWindowsPreset(); SaveItems(); Invalidate(); }; Controls.Add(_presetCombo); RefreshProfiles(); } _presetCombo.Bounds = new Rectangle(presetRect.X + 8, presetRect.Y + 4, presetRect.Width - 16, presetRect.Height - 8);
        _saveRect = new Rectangle(presetRect.Right + 12, 68, 115, 38); DrawBox(g, _saveRect, keyBg, line, 8); DrawCentered(g, "儲存變更", _saveRect, 10, Color.Silver);
        _hotkeyRect = new Rectangle(_saveRect.Right + 12, 68, 175, 38); DrawBox(g, _hotkeyRect, keyBg, line, 8); DrawCentered(g, "總覽鍵：" + _showAllHotkey, _hotkeyRect, 9, Color.Silver);
        _addRect = new Rectangle(ClientSize.Width - pad - 342, 68, 164, 38); DrawBox(g, _addRect, Color.FromArgb(42, 76, 67), Color.FromArgb(58, 122, 105), 8); DrawCentered(g, "+ 新增鍵盤快捷鍵", _addRect, 9, accent); _keyboardAddHitTarget.Bounds = _addRect;
        _addMouseRect = new Rectangle(ClientSize.Width - pad - 168, 68, 168, 38); DrawBox(g, _addMouseRect, Color.FromArgb(48, 59, 78), Color.FromArgb(69, 91, 124), 8); DrawCentered(g, "+ 新增滑鼠快捷鍵", _addMouseRect, 9, Color.FromArgb(160, 194, 235));
        _keyboardRect = new Rectangle(pad, 126, width, 224); DrawBox(g, _keyboardRect, surface, line, 12); if (_mode == "鍵盤") DrawKeyboard(g); else DrawMousePanel(g);
        int bodyTop = 370, bodyHeight = ClientSize.Height - bodyTop - 30, leftWidth = (int)(width * .72);
        _listRect = new Rectangle(pad, bodyTop, leftWidth, bodyHeight); _detailRect = new Rectangle(pad + leftWidth + 16, bodyTop, width - leftWidth - 16, bodyHeight);
        DrawBox(g, _listRect, surface, line, 12); DrawBox(g, _detailRect, surface, line, 12); DrawCategories(g); DrawList(g); DrawDetails(g);
        var searchRect = new Rectangle(_listRect.X + 160, _listRect.Y + 13, _listRect.Width - 180, 34); DrawBox(g, searchRect, bg, line, 7); _search.Bounds = new Rectangle(searchRect.X + 10, searchRect.Y + 4, searchRect.Width - 20, 26);
    }
    private readonly string[] MouseActionNames = ["左鍵", "右鍵", "中鍵", "側鍵 B4", "側鍵 B5", "側鍵 B6", "側鍵 B7", "側鍵 B8", "側鍵 B9", "側鍵 B10", "側鍵 B11", "側鍵 B12", "側鍵 B13", "向上滾動", "向下滾動", "左傾斜", "右傾斜"];
    private void DrawMousePanel(Graphics g)
    {
        var left = new Rectangle(_keyboardRect.X + 12, _keyboardRect.Y + 12, 440, _keyboardRect.Height - 24);
        using var backdrop = new SolidBrush(Color.FromArgb(34, 41, 46)); g.FillRectangle(backdrop, _keyboardRect.X + 462, _keyboardRect.Y + 1, _keyboardRect.Width - 463, _keyboardRect.Height - 2);
        DrawText(g, "動作", 14, FontStyle.Regular, Color.Silver, left.X + 8, left.Y + 4);
        int rowH = Math.Min(29, (left.Height - 35) / MouseActionNames.Length);
        for (int i = 0; i < MouseActionNames.Length; i++) { var action = MouseActionNames[i]; int y = left.Y + 34 + i * rowH; var label = new Rectangle(left.X + 4, y, 190, rowH - 2); var value = new Rectangle(label.Right + 3, y, 226, rowH - 2); using var lb = new SolidBrush(Color.FromArgb(17, 19, 20)); g.FillRectangle(lb, label); bool selected = _selected?.Command == action && _selected.Category == "滑鼠"; using var vb = new SolidBrush(selected ? Color.FromArgb(170, 75, 42) : Color.FromArgb(43, 68, 105)); g.FillRectangle(vb, value); DrawText(g, action, 9, FontStyle.Regular, Color.Gainsboro, label.X + 8, y + 4); var item = _items.FirstOrDefault(a => a.Category == "滑鼠" && a.Command == action); DrawText(g, item?.Keys ?? "設定動作…", 9, FontStyle.Regular, Color.WhiteSmoke, value.X + 9, y + 4, value.Width - 14); }
        int cx = _keyboardRect.X + 462 + (_keyboardRect.Width - 462) / 2; int cy = _keyboardRect.Y + 18;
        DrawText(g, "滑鼠按鍵配置", 12, FontStyle.Bold, Color.Silver, cx - 78, cy);
        var body = new Rectangle(cx - 68, cy + 34, 136, 130); DrawBox(g, body, Color.FromArgb(15, 17, 19), Color.FromArgb(83, 91, 96), 40);
        DrawBox(g, new Rectangle(cx - 61, cy + 40, 60, 52), Color.FromArgb(37, 43, 47), Color.FromArgb(72, 80, 84), 20); DrawBox(g, new Rectangle(cx + 1, cy + 40, 60, 52), Color.FromArgb(37, 43, 47), Color.FromArgb(72, 80, 84), 20); DrawBox(g, new Rectangle(cx - 7, cy + 41, 14, 35), Color.FromArgb(65, 73, 78), line, 6);
        DrawMouseTag(g, "左鍵", new Rectangle(cx - 200, cy + 50, 72, 28)); DrawMouseTag(g, "右鍵", new Rectangle(cx + 128, cy + 50, 72, 28)); DrawMouseTag(g, "中鍵", new Rectangle(cx - 36, cy + 92, 72, 28));
        string[] side = ["B4", "B5", "B6", "B7", "B8", "B9", "B10", "B11", "B12", "B13"];
        for (int i = 0; i < side.Length; i++) { bool l = i < 5; int n = l ? i : i - 5; var r = new Rectangle(l ? cx - 218 : cx + 146, cy + 15 + n * 26, 54, 22); DrawMouseTag(g, side[i], r); }
        DrawMouseTag(g, "滾輪 ↑↓", new Rectangle(cx - 48, cy + 168, 96, 24));
    }
    private void DrawMouseTag(Graphics g, string text, Rectangle r) { using var b = new SolidBrush(Color.FromArgb(47, 79, 112)); g.FillRectangle(b, r); DrawCentered(g, text, r, 9, Color.WhiteSmoke); }
    private string? HitMouseKey(Point p) { int lx = _keyboardRect.X + 16, ly = _keyboardRect.Y + 46, rh = Math.Min(29, (_keyboardRect.Height - 48) / MouseActionNames.Length); for (int i=0;i<MouseActionNames.Length;i++) if (new Rectangle(lx, ly+i*rh, 430, rh-2).Contains(p)) return MouseActionNames[i]; return null; }
    private void SelectMouseAction(string action) { _mode = "滑鼠"; _selected = _items.FirstOrDefault(i => i.Category == "滑鼠" && i.Command == action); using var form = new ShortcutEditForm(_selected ?? new ShortcutItem { Category="滑鼠", Command=action, Keys=action }); if (form.ShowDialog(this) == DialogResult.OK && form.Result != null) { form.Result.Category = "滑鼠"; form.Result.Command = action; if (_selected == null) _items.Add(form.Result); else { _selected.Keys = form.Result.Keys; _selected.Description = form.Result.Description; } _preset = "自訂快捷鍵"; _selected = form.Result; SaveItems(); } Invalidate(); }
    private void DrawKeyboard(Graphics g)
    {
        int x0 = _keyboardRect.X + 14, y0 = _keyboardRect.Y + 14, gap = 5, kw = Math.Max(47, (_keyboardRect.Width - 40) / 16), kh = 34;
        string[] top = ["Esc", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12"];
        for (int i = 0; i < top.Length; i++) DrawKey(g, top[i], new Rectangle(x0 + i * (kw + gap), y0, kw, kh));
        string[][] rows = [["`", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "Backspace"], ["Tab", "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]", "\\"], ["Caps", "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'", "Enter"], ["Shift", "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "Shift"], ["Ctrl", "Win", "Alt", "Space", "Alt", "Ctrl", "←", "↑", "↓", "→"]];
        for (int r = 0; r < rows.Length; r++) { int y = y0 + (r + 1) * (kh + 5), x = x0; foreach (var k in rows[r]) { int w = k is "Backspace" or "Enter" or "Caps" ? kw + 22 : k == "Shift" ? kw + 27 : k == "Space" ? kw * 5 + gap * 4 : kw; DrawKey(g, k, new Rectangle(x, y, w, kh)); x += w + gap; } }
    }
    private void DrawKey(Graphics g, string key, Rectangle rect) { bool active = _selected != null && _selected.Keys.Split('+').Any(k => k.Trim().Equals(key, StringComparison.OrdinalIgnoreCase)); DrawBox(g, rect, active ? Color.FromArgb(44, 70, 64) : keyBg, active ? accent : line, 6); using var f = new Font(Font.FontFamily, 9); var sz = g.MeasureString(key, f); using var b = new SolidBrush(active ? accent : Color.Silver); g.DrawString(key, f, b, rect.X + (rect.Width - sz.Width) / 2, rect.Y + (rect.Height - sz.Height) / 2); int count = _items.Count(i => i.Keys.Split('+').Any(k => k.Trim().Equals(key, StringComparison.OrdinalIgnoreCase))); if (count > 0) DrawText(g, count.ToString(), 8, FontStyle.Regular, Color.Gray, rect.Right - 14, rect.Y + 2); }
    private void DrawCategories(Graphics g) { DrawText(g, "快捷鍵類別", 11, FontStyle.Bold, Color.WhiteSmoke, _listRect.X + 16, _listRect.Y + 16); int y = _listRect.Y + 96; foreach (var cat in _categories) { var r = new Rectangle(_listRect.X + 10, y, 145, 36); bool active = cat == _category; if (active) DrawBox(g, r, Color.FromArgb(43, 49, 51), line, 6); DrawText(g, active ? "●  " + cat : "   " + cat, 10, active ? FontStyle.Bold : FontStyle.Regular, active ? accent : Color.Silver, r.X + 5, r.Y + 9); y += 41; } using var p = new Pen(line); g.DrawLine(p, _listRect.X + 158, _listRect.Y, _listRect.X + 158, _listRect.Bottom); }
    private List<ShortcutItem> Filtered() => _items.Where(i => (_category == "全部" || i.Category == _category) && (string.IsNullOrWhiteSpace(_query) || (i.Command + i.Keys + i.Description).Contains(_query, StringComparison.OrdinalIgnoreCase))).ToList();
    private void DrawList(Graphics g) { int x = _listRect.X + 172, y = _listRect.Y + 14, w = _listRect.Width - 190; const int shortcutWidth = 184; int divider = x + w - shortcutWidth - 12; DrawText(g, "命令", 10, FontStyle.Bold, Color.Silver, x + 12, y + 9); DrawText(g, "快捷鍵", 9, FontStyle.Bold, Color.Silver, divider + 8, y + 9); using (var p = new Pen(line)) { g.DrawLine(p, x, y + 37, x + w, y + 37); g.DrawLine(p, divider, y + 3, divider, y + 36); } var list = Filtered(); int rowY = y + 38; int visible = Math.Max(1, (_listRect.Bottom - rowY - 8) / 42); _listScroll = Math.Clamp(_listScroll, 0, Math.Max(0, list.Count - visible)); for (int i = _listScroll; i < list.Count && rowY + 42 < _listRect.Bottom; i++, rowY += 42) { var item = list[i]; var r = new Rectangle(x, rowY, w, 42); bool sel = item == _selected; if (sel) DrawBox(g, r, Color.FromArgb(42, 47, 49), line, 2); DrawSingleLine(g, item.Command, new Rectangle(r.X + 12, r.Y + 7, Math.Max(50, divider - r.X - 24), 28), 10, sel ? FontStyle.Bold : FontStyle.Regular, sel ? Color.WhiteSmoke : Color.Silver); DrawSingleLine(g, item.Keys, new Rectangle(divider + 8, r.Y + 7, shortcutWidth - 22, 28), 9, FontStyle.Regular, sel ? accent : Color.Silver); using var p = new Pen(line); g.DrawLine(p, r.X, r.Bottom, r.Right, r.Bottom); } if (list.Count == 0) DrawText(g, "沒有符合的快捷鍵", 10, FontStyle.Regular, Color.Gray, x + 12, rowY + 14); if (list.Count > visible) { int tx=x+w-5, ty=y+39, th=_listRect.Height-58; using var t=new SolidBrush(Color.FromArgb(29,33,35));g.FillRectangle(t,tx,ty,5,th);int hh=Math.Max(25,th*visible/list.Count);using var h=new SolidBrush(Color.FromArgb(95,105,110));g.FillRectangle(h,tx,ty+(th-hh)*_listScroll/Math.Max(1,list.Count-visible),5,hh); } }
    private static void DrawSingleLine(Graphics g, string text, Rectangle bounds, float size, FontStyle style, Color color) { var state = g.Save(); g.SetClip(bounds); using var f = new Font("Microsoft JhengHei UI", size, style); using var b = new SolidBrush(color); using var sf = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center }; g.DrawString(text, f, b, bounds, sf); g.Restore(state); }
    private void DrawDetails(Graphics g) { int x = _detailRect.X + 20, y = _detailRect.Y + 20 - _detailScroll, w = _detailRect.Width - 42; var clip = new Rectangle(_detailRect.X + 1, _detailRect.Y + 1, _detailRect.Width - 10, _detailRect.Height - 58); var oldClip = g.Clip; g.SetClip(clip); DrawText(g, _selected == null ? "快捷鍵資訊" : "命令名稱：" + _selected.Command, 12, FontStyle.Bold, Color.WhiteSmoke, x, y, w); using (var p = new Pen(line)) g.DrawLine(p, _detailRect.X, y + 40, _detailRect.Right, y + 40); DrawText(g, "指令描述", 10, FontStyle.Bold, Color.Silver, x, y + 58); DrawText(g, _selected?.Description ?? "選擇清單或上方鍵盤按鍵，查看快捷鍵用途。", 11, FontStyle.Regular, Color.Gainsboro, x, y + 88, w - 5); if (_selected != null) { DrawText(g, "快捷鍵", 10, FontStyle.Bold, Color.Silver, x, y + 150); DrawText(g, _selected.Keys, 12, FontStyle.Bold, accent, x, y + 176, w); DrawText(g, "分類：" + _selected.Category, 10, FontStyle.Regular, Color.Gray, x, y + 215, w); } g.Clip = oldClip; var track = new Rectangle(_detailRect.Right - 8, _detailRect.Y + 12, 4, _detailRect.Height - 72); using var tb = new SolidBrush(Color.FromArgb(29, 33, 35)); g.FillRectangle(tb, track); int thumbH = Math.Max(30, track.Height * 130 / 300); using var th = new SolidBrush(Color.FromArgb(95, 105, 110)); g.FillRectangle(th, new Rectangle(track.X, track.Y + (_detailScroll > 0 ? track.Height - thumbH : 0), track.Width, thumbH)); _deleteRect = new Rectangle(_detailRect.Right - 104, _detailRect.Bottom - 52, 82, 34); _editRect = new Rectangle(_detailRect.Right - 196, _detailRect.Bottom - 52, 82, 34); DrawBox(g, _editRect, keyBg, line, 7); DrawCentered(g, "編輯", _editRect, 10, Color.Silver); DrawBox(g, _deleteRect, Color.FromArgb(59, 38, 39), Color.FromArgb(93, 53, 55), 7); DrawCentered(g, "刪除", _deleteRect, 10, Color.FromArgb(235, 150, 150)); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_closeRect.Contains(e.Location)) { Close(); return; } if (_maxRect.Contains(e.Location)) { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; return; } if (_minRect.Contains(e.Location)) { WindowState = FormWindowState.Minimized; return; }
        if (_hideHotspotRect.Contains(e.Location)) { Hide(); return; }
        if (e.Y < 38) { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); return; }
        if (_keyboardTabRect.Contains(e.Location)) { _mode = "鍵盤"; Invalidate(); return; }
        if (_mouseTabRect.Contains(e.Location)) { using var mouseView = new MouseManagerForm(_items, SaveItems); mouseView.ShowDialog(this); Invalidate(); return; }
        if (_hotkeyRect.Contains(e.Location)) { using var dlg = new HotkeyEditForm(_showAllHotkey); if (dlg.ShowDialog(this) == DialogResult.OK) { _showAllHotkey = dlg.Hotkey; SaveItems(); Invalidate(); } return; }
        if (_addMouseRect.Contains(e.Location)) { _mode = "滑鼠"; using var mouseView = new MouseManagerForm(_items, SaveItems); mouseView.ShowDialog(this); Invalidate(); return; }
        if (_saveRect.Contains(e.Location)) { SaveItems(); return; } if (_editRect.Contains(e.Location) && _selected != null) { EditItem(_selected); return; } if (_deleteRect.Contains(e.Location)) { DeleteSelected(); return; }
        if (_keyboardRect.Contains(e.Location)) { if (_mode == "鍵盤") { var key = HitKey(e.Location); if (key != null) SelectKey(key); } else { var mouseKey = HitMouseKey(e.Location); if (mouseKey != null) SelectMouseAction(mouseKey); } return; }
        if (_listRect.Contains(e.Location)) { if (e.X < _listRect.X + 160) { int idx = (e.Y - (_listRect.Y + 96)) / 41; if (idx >= 0 && idx < _categories.Length) _category = _categories[idx]; } else { int idx = (e.Y - (_listRect.Y + 66)) / 42; var list = Filtered(); _selected = idx >= 0 && idx < list.Count ? list[idx] : null; } Invalidate(); }
    }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (_detailRect.Contains(PointToClient(Cursor.Position))) { _detailScroll = Math.Clamp(_detailScroll - Math.Sign(e.Delta) * 50, 0, 220); Invalidate(_detailRect); } else if (_listRect.Contains(PointToClient(Cursor.Position))) { _listScroll = Math.Max(0, _listScroll - Math.Sign(e.Delta) * 2); Invalidate(_listRect); } }
    private string? HitKey(Point point) { int x0 = _keyboardRect.X + 14, y0 = _keyboardRect.Y + 14, gap = 5, kw = Math.Max(47, (_keyboardRect.Width - 40) / 16), kh = 34; string[] top = ["Esc", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12"]; for (int i = 0; i < top.Length; i++) if (new Rectangle(x0 + i * (kw + gap), y0, kw, kh).Contains(point)) return top[i]; string[][] rows = [["`", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "Backspace"], ["Tab", "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]", "\\"], ["Caps", "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'", "Enter"], ["Shift", "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "Shift"], ["Ctrl", "Win", "Alt", "Space", "Alt", "Ctrl", "←", "↑", "↓", "→"]]; for (int r = 0; r < rows.Length; r++) { int y = y0 + (r + 1) * (kh + 5), x = x0; foreach (var k in rows[r]) { int w = k is "Backspace" or "Enter" or "Caps" ? kw + 22 : k == "Shift" ? kw + 27 : k == "Space" ? kw * 5 + gap * 4 : kw; if (new Rectangle(x, y, w, kh).Contains(point)) return k; x += w + gap; } } return null; }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); bool before = _minRect.Contains(_mousePoint) || _maxRect.Contains(_mousePoint) || _closeRect.Contains(_mousePoint); bool now = _minRect.Contains(e.Location) || _maxRect.Contains(e.Location) || _closeRect.Contains(e.Location); _mousePoint = e.Location; if (before || now) Invalidate(new Rectangle(ClientSize.Width - 150, 0, 150, 42)); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _mousePoint = new Point(-1, -1); Invalidate(new Rectangle(ClientSize.Width - 150, 0, 150, 42)); }
    private static void DrawTitleButton(Graphics g, Rectangle r, string glyph, Color fill) { using var b = new SolidBrush(fill); g.FillRectangle(b, r); using var f = new Font("Segoe UI", 12); using var brush = new SolidBrush(Color.Gainsboro); var size = g.MeasureString(glyph, f); g.DrawString(glyph, f, brush, r.X + (r.Width - size.Width) / 2, r.Y + (r.Height - size.Height) / 2 - 1); }
    private void SelectKey(string key) { _selected = _items.FirstOrDefault(i => i.Keys.Split('+').Any(k => k.Trim().Equals(key, StringComparison.OrdinalIgnoreCase))); Invalidate(); }
    private void DeleteSelected() { if (_selected == null) return; if (_preset == "Windows") _preset = "自訂快捷鍵"; _items.Remove(_selected); _selected = null; SaveItems(); Invalidate(); }
    private void EditItem(ShortcutItem? item) { using var form = new ShortcutEditForm(item); if (form.ShowDialog(this) != DialogResult.OK || form.Result == null) return; if (_preset == "Windows") _preset = "自訂快捷鍵"; if (item == null) _items.Add(form.Result); else { item.Command = form.Result.Command; item.Keys = form.Result.Keys; item.Category = form.Result.Category; item.Description = form.Result.Description; } _selected = item ?? form.Result; SaveItems(); _overview?.Reload(_showAllHotkey); Invalidate(); }
    private void RefreshProfiles() { if (_presetCombo == null) return; var selected = _preset; _presetCombo.Items.Clear(); _presetCombo.Items.AddRange(new object[] { "目前軟體", "Windows" }); foreach (var p in _profiles) _presetCombo.Items.Add(p.Name); _presetCombo.Items.Add("+ 新增軟體…"); _presetCombo.SelectedItem = _presetCombo.Items.Contains(selected) ? selected : "目前軟體"; }
    private void AddProfile() { using var f = new ProfileEditForm(); if (f.ShowDialog(this) != DialogResult.OK || f.Profile == null) return; if (_profiles.Any(p => p.Name.Equals(f.Profile.Name, StringComparison.OrdinalIgnoreCase))) { MessageBox.Show(this, "這個軟體名稱已存在。"); return; } _profiles.Add(f.Profile); _activeProfile = f.Profile; _preset = f.Profile.Name; _items.Clear(); SaveItems(); }
    private void LoadItems() { try { if (File.Exists(_dataFile)) { var data = JsonSerializer.Deserialize<ShortcutData>(File.ReadAllText(_dataFile)); if (data != null) { _preset = data.Preset == "自訂快捷鍵" ? "目前軟體" : data.Preset; _showAllHotkey = data.ShowAllHotkey; _mode = data.Mode; if (data.Profiles != null) _profiles.AddRange(data.Profiles); if (_preset == "Windows") LoadWindowsPreset(); else if (_profiles.Count > 0) { _activeProfile = _profiles.FirstOrDefault(p => p.Name == _preset) ?? _profiles[0]; _preset = _activeProfile.Name; _items.AddRange(_activeProfile.Items); } else if (data.Items != null) _items.AddRange(data.Items); } } } catch { } if (_items.Count == 0 && _preset == "Windows") LoadWindowsPreset(); }
    private void LoadWindowsPreset() { _items.Clear(); _items.AddRange(WindowsShortcuts.Create()); }
    private void SaveItems() { if (_activeProfile != null) _activeProfile.Items = _items.ToList(); var data = new ShortcutData { Preset = _preset, ShowAllHotkey = _showAllHotkey, Mode = _mode, Items = _items, Profiles = _profiles }; File.WriteAllText(_dataFile, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true })); _overview?.Reload(_showAllHotkey); }
    private static void DrawText(Graphics g, string text, float size, FontStyle style, Color color, int x, int y, int width = 0) { using var f = new Font("Microsoft JhengHei UI", size, style); using var b = new SolidBrush(color); if (width > 0) g.DrawString(text, f, b, new RectangleF(x, y, width, 100)); else g.DrawString(text, f, b, x, y); }
    private static void DrawCentered(Graphics g, string text, Rectangle r, float size, Color color) { using var f = new Font("Microsoft JhengHei UI", size); using var b = new SolidBrush(color); var s = g.MeasureString(text, f); g.DrawString(text, f, b, r.X + (r.Width - s.Width) / 2, r.Y + (r.Height - s.Height) / 2); }
    private static void DrawBox(Graphics g, Rectangle r, Color fill, Color border, int radius) { using var path = new GraphicsPath(); path.AddArc(r.X, r.Y, radius * 2, radius * 2, 180, 90); path.AddArc(r.Right - radius * 2, r.Y, radius * 2, radius * 2, 270, 90); path.AddArc(r.Right - radius * 2, r.Bottom - radius * 2, radius * 2, radius * 2, 0, 90); path.AddArc(r.X, r.Bottom - radius * 2, radius * 2, radius * 2, 90, 90); path.CloseFigure(); using var b = new SolidBrush(fill); using var p = new Pen(border); g.FillPath(b, path); g.DrawPath(p, path); }
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    private delegate IntPtr LowLevelKeyboardProc(int code, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] private struct LowLevelKeyboardData { public uint VirtualKey, ScanCode, Flags, Time; public IntPtr ExtraInfo; }
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int hookId, LowLevelKeyboardProc callback, IntPtr module, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("kernel32.dll", CharSet = CharSet.Auto)] private static extern IntPtr GetModuleHandle(string? moduleName);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}

internal static class WindowsShortcuts
{
    public static List<ShortcutItem> Create() =>
    [
        new() { Category="系統", Command="開啟設定", Keys="Win + I", Description="開啟 Windows 設定。" },
        new() { Category="系統", Command="鎖定電腦", Keys="Win + L", Description="鎖定 Windows。" },
        new() { Category="系統", Command="開啟檔案總管", Keys="Win + E", Description="開啟檔案總管。" },
        new() { Category="系統", Command="開啟工作管理員", Keys="Ctrl + Shift + Esc", Description="開啟工作管理員。" },
        new() { Category="系統", Command="開啟執行視窗", Keys="Win + R", Description="開啟執行對話框。" },
        new() { Category="系統", Command="表情符號面板", Keys="Win + .", Description="開啟表情符號與符號面板。" },
        new() { Category="系統", Command="剪貼簿歷程記錄", Keys="Win + V", Description="顯示剪貼簿歷程記錄。" },
        new() { Category="系統", Command="投射畫面", Keys="Win + P", Description="選擇投影或顯示模式。" },
        new() { Category="系統", Command="放大鏡", Keys="Win + +", Description="開啟螢幕放大鏡。" },
        new() { Category="視窗", Command="切換應用程式", Keys="Alt + Tab", Description="在開啟的應用程式間切換。" },
        new() { Category="視窗", Command="工作檢視", Keys="Win + Tab", Description="檢視桌面與開啟中的視窗。" },
        new() { Category="視窗", Command="貼齊視窗左側", Keys="Win + ←", Description="將目前視窗貼齊螢幕左側。" },
        new() { Category="視窗", Command="貼齊視窗右側", Keys="Win + →", Description="將目前視窗貼齊螢幕右側。" },
        new() { Category="視窗", Command="最小化所有視窗", Keys="Win + M", Description="最小化所有視窗。" },
        new() { Category="視窗", Command="還原最小化視窗", Keys="Win + Shift + M", Description="還原先前最小化的視窗。" },
        new() { Category="視窗", Command="關閉目前視窗", Keys="Alt + F4", Description="關閉目前應用程式或視窗。" },
        new() { Category="檔案", Command="複製", Keys="Ctrl + C", Description="複製選取的內容。" },
        new() { Category="檔案", Command="剪下", Keys="Ctrl + X", Description="剪下選取的內容。" },
        new() { Category="檔案", Command="貼上", Keys="Ctrl + V", Description="貼上剪貼簿內容。" },
        new() { Category="檔案", Command="復原", Keys="Ctrl + Z", Description="復原上一步操作。" },
        new() { Category="檔案", Command="重做", Keys="Ctrl + Y", Description="重做上一步操作。" },
        new() { Category="檔案", Command="全選", Keys="Ctrl + A", Description="選取目前文件或清單的所有內容。" },
        new() { Category="檔案", Command="儲存", Keys="Ctrl + S", Description="儲存目前檔案。" },
        new() { Category="檔案", Command="列印", Keys="Ctrl + P", Description="開啟列印對話框。" },
        new() { Category="文字編輯", Command="尋找", Keys="Ctrl + F", Description="在目前頁面或文件中尋找文字。" },
        new() { Category="文字編輯", Command="重新命名", Keys="F2", Description="重新命名選取的檔案或項目。" },
        new() { Category="文字編輯", Command="刪除至資源回收筒", Keys="Delete", Description="刪除選取項目。" },
        new() { Category="文字編輯", Command="永久刪除", Keys="Shift + Delete", Description="不經資源回收筒刪除選取項目。" },
        new() { Category="瀏覽器", Command="重新整理", Keys="Ctrl + R", Description="重新載入目前頁面。" },
        new() { Category="瀏覽器", Command="新分頁", Keys="Ctrl + T", Description="開啟新分頁。" },
        new() { Category="瀏覽器", Command="關閉分頁", Keys="Ctrl + W", Description="關閉目前分頁。" },
        new() { Category="瀏覽器", Command="恢復關閉的分頁", Keys="Ctrl + Shift + T", Description="重新開啟最近關閉的分頁。" },
        new() { Category="瀏覽器", Command="下載", Keys="Ctrl + J", Description="開啟下載清單。" },
        new() { Category="系統", Command="螢幕截圖工具", Keys="Win + Shift + S", Description="選取螢幕區域並截圖。" }
    ];
}
internal sealed class MouseManagerForm : Form
{
    private readonly List<ShortcutItem> _items;
    private readonly Action _save;
    private readonly string[] _actions = ["按鈕1", "按鈕2", "按鈕3", "按鈕4", "按鈕5", "按鈕6", "按鈕7", "按鈕8", "按鈕9", "按鈕10", "按鈕11", "按鈕12", "按鈕13", "向上滾動", "向下滾動", "左傾斜", "右傾斜"];
    public MouseManagerForm(List<ShortcutItem> items, Action save) { _items = items; _save = save; Text = "滑鼠快捷鍵管理器"; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(1100, 760); MinimumSize = new Size(900, 620); FormBorderStyle = FormBorderStyle.None; BackColor = Color.FromArgb(34, 41, 46); ForeColor = Color.Gainsboro; DoubleBuffered = true; }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); var g = e.Graphics; g.Clear(BackColor); using var divider = new Pen(Color.FromArgb(60, 68, 74)); g.DrawLine(divider, 452, 0, 452, Height);
        using var leftBg = new SolidBrush(Color.FromArgb(15, 17, 19)); g.FillRectangle(leftBg, 0, 0, 452, Height);
        Draw(g, "滑鼠動作", new Rectangle(20, 18, 410, 36), 17, true);
        for (int i = 0; i < _actions.Length; i++) { int y = 64 + i * 39; if (y + 36 > Height - 10) break; using var a = new SolidBrush(Color.FromArgb(21, 23, 24)); g.FillRectangle(a, 12, y, 190, 35); var item = _items.FirstOrDefault(x => x.Category == "滑鼠" && x.Command == _actions[i]); using var b = new SolidBrush(item == null ? Color.FromArgb(43, 68, 105) : Color.FromArgb(165, 76, 43)); g.FillRectangle(b, 205, y, 235, 35); Draw(g, _actions[i], new Rectangle(22, y, 175, 35), 11, false); Draw(g, item?.Keys ?? "設定動作…", new Rectangle(218, y, 215, 35), 11, false); }
        Draw(g, "滑鼠按鍵配置", new Rectangle(560, 28, 430, 35), 16, true, true);
        int cx = 770, cy = 365; using var body = new SolidBrush(Color.FromArgb(12, 14, 16)); g.FillEllipse(body, cx - 94, cy - 220, 188, 410); using var outline = new Pen(Color.FromArgb(100, 110, 115), 3); g.DrawEllipse(outline, cx - 94, cy - 220, 188, 410); using var wheel = new SolidBrush(Color.FromArgb(68, 77, 82)); g.FillRectangle(wheel, cx - 12, cy - 202, 24, 92);
        DrawMouseTag(g, "B5", cx - 245, cy - 170, Color.FromArgb(47, 100, 110)); DrawMouseTag(g, "B6", cx - 245, cy - 65, Color.FromArgb(47, 79, 112)); DrawMouseTag(g, "B4", cx - 245, cy + 30, Color.FromArgb(165, 76, 43)); DrawMouseTag(g, "B7", cx - 245, cy + 130, Color.FromArgb(47, 79, 112)); DrawMouseTag(g, "B8", cx - 245, cy + 220, Color.FromArgb(86, 80, 113)); DrawMouseTag(g, "B9", cx - 245, cy + 300, Color.FromArgb(47, 100, 110));
        DrawMouseTag(g, "B11", cx + 185, cy - 170, Color.FromArgb(47, 100, 110)); DrawMouseTag(g, "B1", cx + 185, cy - 80, Color.FromArgb(47, 79, 112)); DrawMouseTag(g, "B2", cx + 185, cy + 5, Color.FromArgb(47, 79, 112)); DrawMouseTag(g, "B12", cx + 185, cy + 95, Color.FromArgb(47, 100, 110)); DrawMouseTag(g, "B13", cx + 185, cy + 185, Color.FromArgb(47, 100, 110)); DrawMouseTag(g, "B10", cx + 185, cy + 280, Color.FromArgb(86, 80, 113));
        Draw(g, "按一下左側動作即可設定對應快捷鍵", new Rectangle(500, Height - 52, 550, 28), 10, false, true);
        using var closeBg = new SolidBrush(Color.FromArgb(55, 60, 64)); g.FillRectangle(closeBg, Width - 42, 0, 42, 34); Draw(g, "×", new Rectangle(Width - 42, 0, 42, 34), 18, false, true);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); if (e.Y < 35 && e.X > Width - 45) { Close(); return; } if (e.Y < 35) { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); return; }
        if (e.X < 450 && e.Y >= 64) { int i = (e.Y - 64) / 39; if (i < 0 || i >= _actions.Length) return; var old = _items.FirstOrDefault(x => x.Category == "滑鼠" && x.Command == _actions[i]); using var form = new ShortcutEditForm(old ?? new ShortcutItem { Category = "滑鼠", Command = _actions[i], Keys = "" }); if (form.ShowDialog(this) == DialogResult.OK && form.Result != null) { form.Result.Category = "滑鼠"; form.Result.Command = _actions[i]; if (old == null) _items.Add(form.Result); else { old.Keys = form.Result.Keys; old.Description = form.Result.Description; } _save(); Invalidate(); } }
    }
    private static void DrawMouseTag(Graphics g, string text, int x, int y, Color color) { using var b = new SolidBrush(color); g.FillRectangle(b, x, y, 58, 34); Draw(g, text, new Rectangle(x, y, 58, 34), 12, true, true); }
    private static void Draw(Graphics g, string text, Rectangle r, float size, bool bold, bool center = false) { using var f = new Font("Microsoft JhengHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular); using var b = new SolidBrush(Color.Gainsboro); var sf = new StringFormat { Alignment = center ? StringAlignment.Center : StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter }; g.DrawString(text, f, b, r, sf); }
    [DllImport("user32.dll")] private static extern bool ReleaseCapture(); [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}

internal sealed class ProfileEditForm : Form
{
    public SoftwareProfile? Profile { get; private set; }
    public ProfileEditForm() { Text = "新增軟體快捷鍵設定"; ClientSize = new Size(430, 210); StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; BackColor = Color.FromArgb(24, 27, 29); ForeColor = Color.Gainsboro; Font = new Font("Microsoft JhengHei UI", 10); var name = new TextBox { Location = new Point(20, 48), Width = 385 }; var keyword = new TextBox { Location = new Point(20, 112), Width = 385 }; Controls.AddRange([new Label { Text = "軟體名稱（例如 Excel）", Location = new Point(20, 20), AutoSize = true }, name, new Label { Text = "視窗標題關鍵字（例如 Excel）", Location = new Point(20, 84), AutoSize = true }, keyword]); var ok = new Button { Text = "建立", Location = new Point(315, 158), Width = 90 }; ok.Click += (_, _) => { if (string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(keyword.Text)) { MessageBox.Show(this, "請輸入名稱與視窗標題關鍵字。"); return; } Profile = new SoftwareProfile { Name = name.Text.Trim(), WindowKeyword = keyword.Text.Trim() }; DialogResult = DialogResult.OK; Close(); }; Controls.Add(ok); }
}

internal sealed class ShortcutEditForm : Form
{
    public ShortcutItem? Result { get; private set; }
    private readonly TextBox[] fields = new TextBox[4];
    public ShortcutEditForm(ShortcutItem? source)
    {
        Text = source == null ? "新增快捷鍵 - KeyTip" : "編輯快捷鍵 - KeyTip"; ClientSize = new Size(440, 360); StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; BackColor = Color.FromArgb(24, 27, 29); ForeColor = Color.Gainsboro; Font = new Font("Microsoft JhengHei UI", 10);
        string[] labels = ["指令名稱", "快捷鍵組合", "分類", "用途說明"]; string[] values = [source?.Command ?? "", source?.Keys ?? "", source?.Category ?? "一般", source?.Description ?? ""];
        for (int i = 0; i < fields.Length; i++) { int y = 18 + i * 74; Controls.Add(new Label { Text = labels[i], Location = new Point(22, y), AutoSize = true, ForeColor = Color.Silver }); fields[i] = new TextBox { Text = values[i], Location = new Point(22, y + 24), Width = 395, BackColor = Color.FromArgb(17, 20, 21), ForeColor = Color.Gainsboro, BorderStyle = BorderStyle.FixedSingle }; Controls.Add(fields[i]); }
        fields[1].ReadOnly = true; fields[1].Text = string.IsNullOrWhiteSpace(values[1]) ? "點此欄位後按下快捷鍵組合" : values[1]; fields[1].GotFocus += (_, _) => { if (fields[1].Text == "點此欄位後按下快捷鍵組合") fields[1].Clear(); }; fields[1].KeyDown += CaptureShortcut;
        var cancel = new Button { Text = "取消", Location = new Point(238, 320), Width = 82 }; cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); }; var save = new Button { Text = "儲存", Location = new Point(330, 320), Width = 87, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(42, 76, 67), ForeColor = Color.White }; save.Click += (_, _) => { if (string.IsNullOrWhiteSpace(fields[0].Text) || string.IsNullOrWhiteSpace(fields[1].Text)) { MessageBox.Show(this, "請輸入指令名稱與快捷鍵。", "資料不完整"); return; } Result = new ShortcutItem { Command = fields[0].Text.Trim(), Keys = fields[1].Text.Trim(), Category = fields[2].Text.Trim(), Description = fields[3].Text.Trim() }; DialogResult = DialogResult.OK; Close(); }; Controls.AddRange([cancel, save]);
    }
    private void CaptureShortcut(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) { fields[1].Text = e.KeyCode is Keys.LWin or Keys.RWin ? "Win" : fields[1].Text; e.SuppressKeyPress = true; return; }
        var parts = new List<string>(); if (e.Control) parts.Add("Ctrl"); if (e.Alt) parts.Add("Alt"); if (e.Shift) parts.Add("Shift");
        if (e.KeyCode != Keys.CapsLock && Control.IsKeyLocked(Keys.CapsLock)) parts.Add("CapsLock");
        var main = e.KeyCode switch { Keys.CapsLock => "CapsLock", Keys.Return => "Enter", Keys.Prior => "PageUp", Keys.Next => "PageDown", _ => e.KeyCode.ToString() };
        if (parts.Count == 0 && main is not ("F1" or "F2" or "F3" or "F4" or "F5" or "F6" or "F7" or "F8" or "F9" or "F10" or "F11" or "F12" or "CapsLock" or "Escape" or "Tab" or "Insert" or "Delete" or "Home" or "End" or "PageUp" or "PageDown" or "Up" or "Down" or "Left" or "Right" or "PrintScreen" or "Pause")) { fields[1].Text = "請加入 Ctrl、Alt、Shift 或 Win"; e.SuppressKeyPress = true; return; }
        parts.Add(main); fields[1].Text = string.Join(" + ", parts); e.SuppressKeyPress = true; e.Handled = true;
    }
}

internal sealed class HotkeyEditForm : Form
{
    private readonly TextBox _text = new(); public string Hotkey => _text.Text.Trim();
    public HotkeyEditForm(string current)
    {
        Text = "設定快捷鍵總覽按鍵"; ClientSize = new Size(390, 170); StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; BackColor = Color.FromArgb(24, 27, 29); ForeColor = Color.Gainsboro; Font = new Font("Microsoft JhengHei UI", 10);
        Controls.Add(new Label { Text = "按下此組合鍵顯示全部快捷鍵", Location = new Point(20, 18), AutoSize = true }); _text.Text = current; _text.Location = new Point(20, 55); _text.Width = 345; _text.ReadOnly = true; _text.BackColor = Color.FromArgb(17, 20, 21); _text.ForeColor = Color.Gainsboro; _text.KeyDown += (_, e) => { var p = new List<string>(); if (e.Control) p.Add("Ctrl"); if (e.Alt) p.Add("Alt"); if (e.Shift) p.Add("Shift"); if (e.KeyCode != Keys.CapsLock && Control.IsKeyLocked(Keys.CapsLock)) p.Add("CapsLock"); var k = e.KeyCode; if (k is Keys.ControlKey or Keys.Menu or Keys.ShiftKey or Keys.CapsLock) return; if (p.Count == 0) { MessageBox.Show(this, "請至少搭配 Ctrl、Alt、Shift 或 CapsLock。", "需要修飾鍵"); return; } p.Add(k.ToString()); _text.Text = string.Join(" + ", p); e.SuppressKeyPress = true; };
        var save = new Button { Text = "儲存", Location = new Point(280, 112), Width = 85 }; save.Click += (_, _) => { if (!Hotkey.Contains('+')) return; DialogResult = DialogResult.OK; Close(); }; Controls.AddRange([_text, save]);
    }
}

internal sealed class ShortcutOverviewForm : Form
{
    private readonly string _file; private readonly List<ShortcutItem> _items = []; private string _hotkey; private string _preset = "Windows";
    private double _opacity = 1.0;
    public ShortcutOverviewForm(string file, string hotkey) { _file = file; _hotkey = hotkey; Text = "KeyTip 快捷鍵總覽"; Icon = AppIcon.Load(); StartPosition = FormStartPosition.CenterScreen; Size = new Size(1200, 800); MinimumSize = new Size(800, 560); FormBorderStyle = FormBorderStyle.None; BackColor = Color.Black; ForeColor = Color.WhiteSmoke; DoubleBuffered = true; Reload(hotkey); }
    public void Reload(string hotkey) { _hotkey = hotkey; _items.Clear(); ShortcutData? data = null; try { if (File.Exists(_file)) data = JsonSerializer.Deserialize<ShortcutData>(File.ReadAllText(_file)); } catch { } _preset = data?.Preset ?? "Windows"; if (_preset == "Windows") _items.AddRange(WindowsShortcuts.Create()); else if (data?.Items != null) _items.AddRange(data.Items.Where(i => i != null)); Invalidate(); }
    public void LoadItems(IEnumerable<ShortcutItem> items, string title, string hotkey) { _hotkey = hotkey; _items.Clear(); _items.AddRange(items); Text = title + " 快捷鍵"; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Black);
        using var border = new Pen(Color.FromArgb(55, 55, 55));
        g.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);

        int margin = 20, gap = 12;
        var groups = _items
            .GroupBy(i => string.IsNullOrWhiteSpace(i.Category) ? "一般" : i.Category)
            .Select(x => (Name: x.Key, Items: x.ToList()))
            .ToList();
        if (groups.Count == 0) groups.Add(("快捷鍵", new List<ShortcutItem>()));

        int cols = Math.Clamp((ClientSize.Width - margin * 2) / 330, 1, 4);
        int rows = (groups.Count + cols - 1) / cols;
        int cw = (ClientSize.Width - margin * 2 - gap * (cols - 1)) / cols;
        int availableHeight = Math.Max(100, ClientSize.Height - margin * 2 - 32);
        int ch = Math.Max(100, (availableHeight - gap * (rows - 1)) / rows);
        for (int i = 0; i < groups.Count; i++)
        {
            int col = i % cols, row = i / cols;
            int x = margin + col * (cw + gap), y = margin + row * (ch + gap);
            var header = new Rectangle(x, y, cw, 30);
            using var hb = new SolidBrush(Color.FromArgb(55, 55, 55));
            g.FillRectangle(hb, header);
            Draw(g, groups[i].Name, new Rectangle(x, y + 3, cw, 24), 14, true, Color.WhiteSmoke, true);
            int iy = y + 38;
            foreach (var item in groups[i].Items)
            {
                if (iy + 22 > y + ch - 6) break;
                Draw(g, item.Keys, new Rectangle(x + 8, iy, Math.Min(130, cw / 2), 22), 10, false, Color.Gainsboro);
                Draw(g, item.Command, new Rectangle(x + Math.Min(142, cw / 2 + 8), iy, Math.Max(30, cw - Math.Min(150, cw / 2 + 16)), 22), 10, false, Color.Gainsboro);
                iy += 23;
            }
        }
        using var f = new Font("Microsoft JhengHei UI", 9);
        using var b = new SolidBrush(Color.FromArgb(150, 150, 150));
        g.DrawString($"按 {_hotkey} 再次開啟 · Esc 關閉", f, b, margin, ClientSize.Height - 25);
    }    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Escape) Hide(); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if ((ModifierKeys & Keys.Control) == Keys.Control) { _opacity = Math.Clamp(_opacity + (e.Delta > 0 ? 0.05 : -0.05), 0.25, 1.0); Opacity = _opacity; Invalidate(); } }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left && e.Y < 32) { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); } }
    private static void Draw(Graphics g, string s, Rectangle r, float size, bool bold, Color color, bool center = false) { using var f = new Font("Microsoft JhengHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular); using var b = new SolidBrush(color); var sf = new StringFormat { Alignment = center ? StringAlignment.Center : StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter }; g.DrawString(s, f, b, r, sf); }
    [DllImport("user32.dll")] private static extern bool ReleaseCapture(); [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}

















