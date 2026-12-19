using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Analysis3D.Export;
using Analysis3D.Rendering;

namespace Analysis3D.Ui;

/// <summary>
/// The one window of every 3d_analysis viewer: menu bar (File, View) + toolbar with the same actions, left panel
/// (group combo, search, car list, pickers, part tree), tabs (3D view, Textures, Game textures when the game has them),
/// status bar. Dark theme, English. Everything game-specific comes from <see cref="IGame"/> / <see cref="ICar"/>.
/// </summary>
public sealed class ViewerForm : Form
{
    readonly IGame game;
    readonly Settings settings;
    readonly bool headless;                 // --ui-check: no dialogs, settings not saved
    string? dataFolder;
    List<CarEntry> cars = new();
    CarSession? session;
    readonly Visibility visibility = new();
    string? selectedKey;
    SceneGpu? gpu;
    bool filling;

    // left panel
    readonly ComboBox groupBox = Combo();
    readonly TextBox search = new() { Dock = DockStyle.Top, PlaceholderText = "Search cars...", BackColor = Theme.Surface, ForeColor = Theme.TextMain, BorderStyle = BorderStyle.FixedSingle };
    readonly ListBox carList = new() { Dock = DockStyle.Fill, BackColor = Theme.Panel, ForeColor = Theme.TextMain, BorderStyle = BorderStyle.None, IntegralHeight = false };
    readonly TableLayoutPanel pickers = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(4, 4, 4, 2), BackColor = Theme.Panel };
    readonly Panel pickerHost = new() { Dock = DockStyle.Top, AutoScroll = true, BackColor = Theme.Panel };
    readonly ToolTip pickerTips = new();
    const int PickerRowHeight = 30, MaxPickerRows = 7;
    readonly ComboBox lodBox = Combo();
    readonly List<ComboBox> optionBoxes = new();
    readonly Label partsLabel = SmallLabel("Parts (unticked = not drawn, not exported)");
    readonly TreeView tree = new() { Dock = DockStyle.Fill, CheckBoxes = true, BackColor = Theme.Panel, ForeColor = Theme.TextMain, BorderStyle = BorderStyle.None, HideSelection = false, LineColor = Theme.Grid };
    readonly SplitContainer leftSplit = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 5, BackColor = Theme.Grid };
    readonly SplitContainer mainSplit = new() { Dock = DockStyle.Fill, SplitterWidth = 5, BackColor = Theme.Grid, FixedPanel = FixedPanel.Panel1 };

    // tabs
    readonly ToolStrip tabBar = new() { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, Padding = new Padding(6, 2, 6, 2) };
    readonly Panel tabHost = new() { Dock = DockStyle.Fill, BackColor = Theme.Window };
    readonly List<(ToolStripButton button, Control page)> tabs = new();
    readonly ViewportControl viewport = new() { Dock = DockStyle.Fill };
    readonly ListView texList = DarkList();
    readonly PictureBox texPreview = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Preview };
    readonly Label texInfo = SmallLabel("");
    IReadOnlyList<TextureEntry> carTextures = Array.Empty<TextureEntry>();
    TextureEntry? previewed; byte[]? previewedPixels;
    // game textures
    IGameTextures? gameTexSource;
    IReadOnlyList<TextureEntry> gameTexAll = Array.Empty<TextureEntry>();
    List<TextureEntry> gameTexShown = new();
    readonly ListView gameTexList = DarkList();
    readonly TextBox gameTexSearch = new() { Dock = DockStyle.Top, PlaceholderText = "Filter game textures (words)...", BackColor = Theme.Surface, ForeColor = Theme.TextMain, BorderStyle = BorderStyle.FixedSingle };
    readonly PictureBox gameTexPreview = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Preview };
    readonly Label gameTexInfo = SmallLabel("");
    ToolStripButton? gameTexTab;

    // status
    readonly ToolStripStatusLabel carStatus = new() { TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel triStatus = new() { TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel exportStatus = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripProgressBar progress = new() { Width = 160, Visible = false };
    readonly ToolStripStatusLabel hint = new() { Text = "Drag: orbit (left), pan (right) | F frame all | S frame selected | Ctrl+E/F/B export", ForeColor = Theme.TextMuted };

    // menus + toolbar (kept in sync)
    readonly MenuStrip menu = new() { Dock = DockStyle.Top };
    readonly ToolStrip toolbar = new() { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, Padding = new Padding(6, 3, 6, 3) };
    readonly Dictionary<string, (ToolStripMenuItem item, ToolStripButton? button, Action<bool> apply)> toggles = new();
    ToolStripMenuItem openFileItem = null!, currentLodOnlyItem = null!, exportAllItem = null!, occlusionItem = null!, antialiasMenu = null!;
    ToolStripButton exportAllButton = null!;
    ToolStripDropDownButton aaButton = null!;
    Thread? exportThread; volatile bool exportCancel;

    public ViewerForm(IGame game, string? folderArg, bool headless = false)
    {
        this.game = game;
        this.headless = headless;
        settings = new Settings(game.ToolName);
        Text = game.WindowTitle;
        BackColor = Theme.Window; ForeColor = Theme.TextMain; Font = Theme.UiFont;
        ClientSize = new Size(1500, 950); MinimumSize = new Size(1000, 640);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        BuildMenus();
        BuildToolbar();
        BuildLeftPanel();
        BuildTabs();

        var strip = new StatusStrip { BackColor = Theme.Surface, ForeColor = Theme.TextMain, SizingGrip = false };
        strip.Renderer = new Theme.StripRenderer();
        strip.Items.AddRange([carStatus, new ToolStripSeparator(), triStatus, new ToolStripSeparator(), exportStatus, progress, hint]);

        var right = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Window };
        right.Controls.Add(tabHost); right.Controls.Add(tabBar);
        mainSplit.Panel1.Controls.Add(leftSplit);
        mainSplit.Panel2.Controls.Add(right);
        Controls.Add(mainSplit); Controls.Add(toolbar); Controls.Add(menu); Controls.Add(strip);
        MainMenuStrip = menu;
        Load += (_, _) => Layout2();

        viewport.Items = () =>
        {
            if (session == null || gpu == null) return (Array.Empty<DrawItem>(), -Vector3.One, Vector3.One);
            var items = gpu.Items(session.Current, visibility, selectedKey, out var mn, out var mx);
            return (items, mn, mx);
        };
        viewport.FrameAllRequested += (_, _) => FrameAll();
        if (viewport.EnsureRenderer() is { } r) gpu = new SceneGpu(r);
        ApplyViewSettings();

        if (game.OpenFileFilter != null)
        {
            AllowDrop = true;
            DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
            DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) OpenPath(f[0]); };
        }
        FormClosing += (_, e) => { exportCancel = true; SaveSettings(); };
        FormClosed += (_, _) => { CloseCar(); gpu?.Dispose(); viewport.Renderer?.Dispose(); };

        string? folder = folderArg ?? settings.Get("DataFolder") ?? game.DefaultDataFolder;
        Shown += (_, _) => { if (folder != null) OpenDataFolder(folder, quiet: folderArg == null); else exportStatus.Text = "File > Open game folder (Ctrl+Shift+O)."; };
    }

    // ------------------------------------------------------------------ building

    static ComboBox Combo()
    {
        // owner drawn so the closed box and the list are dark too (a flat system combo keeps a white frame)
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Standard, BackColor = Theme.Surface, ForeColor = Theme.TextMain, Dock = DockStyle.Fill, Margin = new Padding(2), DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 20 };
        c.DrawItem += DrawComboItem;
        Theme.DarkScrollBars(c, "DarkMode_CFD");
        return c;
    }

    static void DrawComboItem(object? sender, DrawItemEventArgs e)
    {
        var box = (ComboBox)sender!;
        bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
        using (var bg = new SolidBrush(sel ? Theme.Selection : Theme.Surface)) e.Graphics.FillRectangle(bg, e.Bounds);
        if (e.Index < 0) return;
        object item = box.Items[e.Index]!;
        int x = e.Bounds.X + 4;
        string text = item.ToString() ?? "";
        if (item is OptionValue v)
        {
            text = v.Label;
            if (v.Swatch is Color c)
            {
                var r = new Rectangle(x, e.Bounds.Y + 3, 26, e.Bounds.Height - 6);
                using var b = new SolidBrush(c); e.Graphics.FillRectangle(b, r);
                using var p = new Pen(Theme.Grid); e.Graphics.DrawRectangle(p, r);
                x += 32;
            }
        }
        TextRenderer.DrawText(e.Graphics, text, Theme.UiFont, new Rectangle(x, e.Bounds.Y, e.Bounds.Right - x, e.Bounds.Height), Theme.TextMain, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
    static Label SmallLabel(string t) => new() { Text = t, Dock = DockStyle.Top, AutoSize = false, Height = 22, ForeColor = Theme.TextMuted, Padding = new Padding(4, 4, 0, 0), BackColor = Theme.Panel };

    static ColumnHeader Col(string text, int width) => new() { Text = text, Width = width };

    static ListView DarkList()
    {
        var l = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, BackColor = Theme.Panel, ForeColor = Theme.TextMain, BorderStyle = BorderStyle.None, OwnerDraw = true };
        l.DrawColumnHeader += (_, e) =>
        {
            using var b = new SolidBrush(Theme.Surface);
            e.Graphics.FillRectangle(b, e.Bounds);
            using var p = new Pen(Theme.Grid);
            e.Graphics.DrawLine(p, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text, Theme.UiFont, Rectangle.Inflate(e.Bounds, -4, 0), Theme.TextMuted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        };
        l.DrawItem += (_, e) => e.DrawDefault = false;
        l.DrawSubItem += (_, e) =>
        {
            // own row drawing: the system highlight of an unfocused list is light grey under light text
            bool sel = e.Item?.Selected == true;
            using var b = new SolidBrush(sel ? Theme.Selection : Theme.Panel);
            e.Graphics.FillRectangle(b, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.SubItem?.Text, Theme.UiFont, Rectangle.Inflate(e.Bounds, -4, 0), Theme.TextMain,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        Theme.DarkScrollBars(l);
        return l;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1;   // dark title bar (Windows 10 20H1+ / 11); ignored elsewhere
        try { DwmSetWindowAttribute(Handle, 20, ref on, 4); } catch { }
    }

    ToolStripMenuItem Item(string text, Keys keys, Action action, string? keyText = null)
    {
        var i = new ToolStripMenuItem(text) { ShortcutKeys = keys, ShortcutKeyDisplayString = keyText };
        i.Click += (_, _) => action();
        return i;
    }

    void BuildMenus()
    {
        Theme.Style(menu);
        var file = new ToolStripMenuItem("&File");
        openFileItem = Item("Open file...", Keys.Control | Keys.O, OpenFile);
        openFileItem.Visible = game.OpenFileFilter != null;
        currentLodOnlyItem = new ToolStripMenuItem("Export the current LOD only") { CheckOnClick = true, Checked = settings.GetBool("CurrentLodOnly", false) };
        currentLodOnlyItem.CheckedChanged += (_, _) => settings.Set("CurrentLodOnly", currentLodOnlyItem.Checked);
        exportAllItem = Item("Export every car...", Keys.None, ExportEveryCar);
        file.DropDownItems.AddRange([
            Item("Open game folder...", Keys.Control | Keys.Shift | Keys.O, PickDataFolder), openFileItem, new ToolStripSeparator(),
            Item("Export OBJ...", Keys.Control | Keys.E, () => Export("obj")),
            Item("Export FBX...", Keys.Control | Keys.F, () => Export("fbx")),
            Item("Export glTF .glb...", Keys.Control | Keys.B, () => Export("glb")),
            currentLodOnlyItem, PartsMenu("Export parts as separate files", false), PartsMenu("Export the selected part", true), new ToolStripSeparator(),
            Item("Export the car's textures...", Keys.None, () => Export("tex")),
            Item("Save the previewed texture...", Keys.Control | Keys.S, SavePreviewed), new ToolStripSeparator(),
            exportAllItem, new ToolStripSeparator(),
            Item("Exit", Keys.None, Close)]);

        var view = new ToolStripMenuItem("&View");
        view.DropDownItems.Add(ToggleItem("wire", "Wireframe", Keys.Control | Keys.W, v => R(r => r.Wireframe = v), false));
        view.DropDownItems.Add(ToggleItem("tex", "Textures", Keys.Control | Keys.T, v => R(r => r.Textured = v), true));
        view.DropDownItems.Add(ToggleItem("alpha", "Texture alpha", Keys.Control | Keys.Shift | Keys.A, v => R(r => r.TextureAlpha = v), true));
        view.DropDownItems.Add(ToggleItem("refl", "Reflections", Keys.Control | Keys.R, v => R(r => r.Reflections = v), true));
        view.DropDownItems.Add(ToggleItem("smooth", "Smooth shading", Keys.None, v => R(r => r.Smooth = v), true));
        occlusionItem = ToggleItem("occl", "Vertex occlusion", Keys.None, v => R(r => r.VertexOcclusion = v), true);
        occlusionItem.Visible = false;
        view.DropDownItems.Add(occlusionItem);
        antialiasMenu = new ToolStripMenuItem("Antialiasing");
        foreach (int n in new[] { 1, 2, 4, 8 })
        {
            var it = new ToolStripMenuItem(n == 1 ? "Off" : $"{n}x MSAA") { Tag = n };
            it.Click += (_, _) => SetAntialiasing(n);
            antialiasMenu.DropDownItems.Add(it);
        }
        view.DropDownItems.Add(antialiasMenu);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(Item("Frame all", Keys.None, FrameAll, "F"));
        view.DropDownItems.Add(Item("Frame selected", Keys.None, FrameSelected, "S"));
        menu.Items.AddRange([file, view]);
        Theme.StyleItems(menu.Items);
    }

    ToolStripMenuItem PartsMenu(string text, bool selected)
    {
        var m = new ToolStripMenuItem(text);
        foreach (var (f, label) in new[] { ("obj", "OBJ..."), ("fbx", "FBX..."), ("glb", "glTF .glb...") }) m.DropDownItems.Add(Item(label, Keys.None, () => ExportParts(f, selected)));
        return m;
    }

    void R(Action<Renderer> a) { if (viewport.Renderer != null) a(viewport.Renderer); viewport.Invalidate(); }

    ToolStripMenuItem ToggleItem(string key, string text, Keys keys, Action<bool> apply, bool fallback)
    {
        var it = new ToolStripMenuItem(text) { ShortcutKeys = keys, Checked = settings.GetBool("View." + key, fallback) };
        it.Click += (_, _) => SetToggle(key, !it.Checked);
        toggles[key] = (it, null, apply);
        return it;
    }

    void SetToggle(string key, bool on)
    {
        var (item, button, apply) = toggles[key];
        item.Checked = on;
        if (button != null) button.Checked = on;
        apply(on);
        settings.Set("View." + key, on);
    }

    public bool Toggle(string key) => toggles[key].item.Checked;

    void BuildToolbar()
    {
        Theme.Style(toolbar);
        ToolStripButton Button(string text, string tip, Action a) { var b = new ToolStripButton(text) { ToolTipText = tip }; b.Click += (_, _) => a(); return b; }
        ToolStripButton Tog(string key, string text, string tip)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, Checked = toggles[key].item.Checked };
            b.Click += (_, _) => SetToggle(key, !b.Checked);
            toggles[key] = (toggles[key].item, b, toggles[key].apply);
            return b;
        }
        exportAllButton = Button("All cars", "Export every car (all formats)", ExportEveryCar);
        aaButton = new ToolStripDropDownButton("AA") { ToolTipText = "Antialiasing (MSAA)" };
        foreach (int n in new[] { 1, 2, 4, 8 })
        {
            var it = new ToolStripMenuItem(n == 1 ? "Off" : $"{n}x MSAA") { Tag = n };
            it.Click += (_, _) => SetAntialiasing(n);
            aaButton.DropDownItems.Add(it);
        }
        toolbar.Items.AddRange([
            Button("Open folder", "Open game folder (Ctrl+Shift+O)", PickDataFolder), new ToolStripSeparator(),
            Button("OBJ", "Export OBJ (Ctrl+E)", () => Export("obj")), Button("FBX", "Export FBX (Ctrl+F)", () => Export("fbx")),
            Button("glb", "Export glTF .glb (Ctrl+B)", () => Export("glb")), PartsButton(), exportAllButton, new ToolStripSeparator(),
            Tog("wire", "Wire", "Wireframe (Ctrl+W)"), Tog("tex", "Tex", "Textures (Ctrl+T)"), Tog("alpha", "Alpha", "Texture alpha (Ctrl+Shift+A)"),
            Tog("refl", "Refl", "Reflections (Ctrl+R)"), Tog("smooth", "Smooth", "Smooth shading"), aaButton, new ToolStripSeparator(),
            Button("Frame", "Frame all (F); S frames the selected part", FrameAll)]);
        Theme.StyleItems(toolbar.Items);
    }

    ContextMenuStrip PartContextMenu()
    {
        var m = new ContextMenuStrip();
        m.Items.AddRange([PartsMenu("Export this part", true), Item("Frame", Keys.None, FrameSelected)]);
        Theme.Style(m); Theme.StyleItems(m.Items);
        return m;
    }

    ToolStripDropDownButton PartsButton()
    {
        var b = new ToolStripDropDownButton("Parts") { ToolTipText = "Export every shown part, or the selected one, as a file of its own" };
        b.DropDownItems.AddRange([PartsMenu("Every part", false), PartsMenu("Selected part", true)]);
        return b;
    }

    void SetAntialiasing(int n)
    {
        if (viewport.Renderer != null) viewport.Renderer.Antialiasing = n;
        viewport.ApplySamples();
        settings.Set("View.aa", n);
        int got = viewport.Renderer?.SupportedSamples() ?? 1;
        foreach (var items in new[] { antialiasMenu.DropDownItems, aaButton.DropDownItems })
            foreach (ToolStripMenuItem it in items) it.Checked = (int)it.Tag! == n;
        aaButton.Text = got > 1 ? $"AA {got}x" : "AA off";
    }

    void ApplyViewSettings()
    {
        foreach (var (key, t) in toggles.ToList()) SetToggle(key, t.item.Checked);
        SetAntialiasing(settings.GetInt("View.aa", 4));
    }

    void BuildLeftPanel()
    {
        groupBox.Dock = DockStyle.Top;
        groupBox.SelectedIndexChanged += (_, _) => { if (!filling) { settings.Set("Group", groupBox.SelectedItem as string); FillCars(); } };
        search.TextChanged += (_, _) => FillCars();
        search.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && carList.Items.Count > 0) { carList.SelectedIndex = 0; OpenListed(); e.SuppressKeyPress = true; } };
        carList.DoubleClick += (_, _) => OpenListed();
        carList.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { OpenListed(); e.SuppressKeyPress = true; } };
        Theme.DarkScrollBars(carList);
        carList.DrawMode = DrawMode.OwnerDrawFixed; carList.ItemHeight = 20;
        carList.DrawItem += (_, e) =>
        {
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(sel ? Theme.Selection : Theme.Panel)) e.Graphics.FillRectangle(bg, e.Bounds);
            if (e.Index >= 0) TextRenderer.DrawText(e.Graphics, carList.Items[e.Index]?.ToString(), Theme.UiFont, Rectangle.Inflate(e.Bounds, -4, 0), sel ? Color.White : Theme.TextMain, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        var top = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel };
        top.Controls.Add(carList); top.Controls.Add(search); top.Controls.Add(groupBox);
        leftSplit.Panel1.Controls.Add(top);

        pickers.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        pickers.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        lodBox.SelectedIndexChanged += (_, _) =>
        {
            if (filling || session == null || lodBox.SelectedIndex < 0) return;
            session.Lod = session.Car.Lods[lodBox.SelectedIndex].Index;
            FillTree(); ShowStatus(); viewport.Invalidate();
        };
        tree.NodeMouseClick += (_, e) => { if (e.Button == MouseButtons.Right) tree.SelectedNode = e.Node; };
        tree.ContextMenuStrip = PartContextMenu();
        tree.AfterCheck += OnAfterCheck;
        tree.AfterSelect += (_, e) =>
        {
            selectedKey = e.Node?.Tag as string;
            ShowStatus(); viewport.Invalidate();
        };
        Theme.DarkScrollBars(tree);
        var bottom = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel };
        // pickers scroll inside a host of at most MaxPickerRows rows, so many options (GT: ~20 switches) never push
        // the part tree off the window
        pickerHost.Controls.Add(pickers);
        bottom.Controls.Add(tree); bottom.Controls.Add(partsLabel); bottom.Controls.Add(pickerHost);
        leftSplit.Panel2.Controls.Add(bottom);
        RebuildPickers();
    }

    void BuildTabs()
    {
        Theme.Style(tabBar);
        tabBar.BackColor = Theme.Window;
        AddTab("3D view", viewport);

        texList.Columns.AddRange([Col("Name", 110), Col("Size", 72), Col("Format", 70), Col("Info", 120), Col("State", 150), Col("Used by", 260)]);
        texList.SelectedIndexChanged += (_, _) => { if (texList.SelectedItems.Count > 0 && texList.SelectedItems[0].Tag is TextureEntry e) Preview(e, texPreview, texInfo); };
        var texSplit = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, BackColor = Theme.Grid };
        texSplit.Panel1.Controls.Add(texList);
        var pv = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Preview };
        texInfo.Dock = DockStyle.Bottom; texInfo.Height = 26;
        pv.Controls.Add(texPreview); pv.Controls.Add(texInfo);
        texSplit.Panel2.Controls.Add(pv);
        Load += (_, _) => SafeSplit(texSplit, Math.Min(760, texSplit.Width * 55 / 100));
        AddTab("Textures", texSplit);
    }

    void BuildGameTexturesTab()
    {
        if (gameTexTab != null) return;
        gameTexList.VirtualMode = true;
        gameTexList.Columns.AddRange([Col("Name", 260), Col("Size", 72), Col("Format", 80), Col("Info", 300)]);
        gameTexList.RetrieveVirtualItem += (_, e) =>
        {
            var t = gameTexShown[e.ItemIndex];
            e.Item = new ListViewItem([t.Name, t.Width > 0 ? $"{t.Width}x{t.Height}" : "", t.Format, t.Info]);
        };
        gameTexList.SelectedIndexChanged += (_, _) => { if (gameTexList.SelectedIndices.Count > 0) Preview(gameTexShown[gameTexList.SelectedIndices[0]], gameTexPreview, gameTexInfo); };
        gameTexSearch.TextChanged += (_, _) => FillGameTextures();
        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, BackColor = Theme.Grid };
        var left = new Panel { Dock = DockStyle.Fill };
        left.Controls.Add(gameTexList); left.Controls.Add(gameTexSearch);
        split.Panel1.Controls.Add(left);
        var pv = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Preview };
        gameTexInfo.Dock = DockStyle.Bottom; gameTexInfo.Height = 26;
        pv.Controls.Add(gameTexPreview); pv.Controls.Add(gameTexInfo);
        split.Panel2.Controls.Add(pv);
        gameTexTab = AddTab("Game textures", split);
        SafeSplit(split, Math.Min(760, Math.Max(200, tabHost.Width * 55 / 100)));
    }

    ToolStripButton AddTab(string text, Control page)
    {
        var b = new ToolStripButton(text) { CheckOnClick = false, Padding = new Padding(10, 2, 10, 2) };
        b.ForeColor = Theme.TextMain;
        page.Visible = tabs.Count == 0;
        page.Dock = DockStyle.Fill;
        tabHost.Controls.Add(page);
        tabs.Add((b, page));
        b.Click += (_, _) => SelectTab(tabs.FindIndex(t => t.button == b));
        b.Checked = tabs.Count == 1;
        tabBar.Items.Add(b);
        return b;
    }

    public void SelectTab(int i)
    {
        if (i < 0 || i >= tabs.Count) return;
        for (int k = 0; k < tabs.Count; k++) { tabs[k].button.Checked = k == i; tabs[k].page.Visible = k == i; }
        if (tabs[i].page == viewport) viewport.Invalidate();
    }

    static void SafeSplit(SplitContainer s, int distance)
    {
        try { if (s.Width > 0) s.SplitterDistance = Math.Clamp(distance, 50, Math.Max(51, s.Width - 60)); } catch { }
    }

    void Layout2()
    {
        SafeSplit(mainSplit, 390);
        mainSplit.Panel1MinSize = 260;
        try { leftSplit.SplitterDistance = Math.Max(150, leftSplit.Height * 42 / 100); } catch { }
    }

    // ------------------------------------------------------------------ data folder and car list

    void PickDataFolder()
    {
        if (headless) return;
        using var d = new FolderBrowserDialog { Description = game.DataFolderHint, UseDescriptionForTitle = true, SelectedPath = dataFolder ?? game.DefaultDataFolder ?? "" };
        if (d.ShowDialog(this) == DialogResult.OK) OpenDataFolder(d.SelectedPath, quiet: false);
    }

    public bool OpenDataFolder(string picked, bool quiet)
    {
        string msg = $"Folder not found: {picked}";
        var folder = Directory.Exists(picked) ? game.ResolveDataFolder(picked, out msg) : null;
        if (folder == null)
        {
            exportStatus.Text = msg + " - File > Open game folder (Ctrl+Shift+O).";
            if (!quiet && !headless) MessageBox.Show(this, msg, game.WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        dataFolder = folder;
        settings.Set("DataFolder", folder);
        try { cars = game.ListCars(folder).ToList(); }
        catch (Exception ex) { cars = new(); exportStatus.Text = "Listing cars failed: " + ex.Message; }
        var groups = cars.Select(c => c.Group).Distinct().ToList();
        filling = true;
        groupBox.Items.Clear();
        groupBox.Visible = groups.Count > 1;
        if (groups.Count > 1)
        {
            groupBox.Items.Add("All groups");
            foreach (var g in groups) groupBox.Items.Add(g);
            int gi = groupBox.Items.IndexOf(settings.Get("Group") ?? "");
            groupBox.SelectedIndex = gi >= 0 ? gi : 0;
        }
        filling = false;
        FillCars();
        exportStatus.Text = $"{cars.Count} cars in {folder}" + (groups.Count > 1 ? " (" + string.Join(", ", groups.Select(g => $"{cars.Count(c => c.Group == g)} {g}")) + ")" : "") + ". Double click a car to open it.";
        gameTexSource = game.GameTextures(folder);
        if (gameTexSource != null)
        {
            BuildGameTexturesTab();
            try { gameTexAll = gameTexSource.List(); } catch (Exception ex) { gameTexAll = Array.Empty<TextureEntry>(); gameTexInfo.Text = ex.Message; }
            FillGameTextures();
        }
        return true;
    }

    void FillCars()
    {
        string f = search.Text.Trim();
        string? g = groupBox.Visible && groupBox.SelectedIndex > 0 ? groupBox.SelectedItem as string : null;
        carList.BeginUpdate();
        carList.Items.Clear();
        foreach (var c in cars)
            if ((g == null || c.Group == g) && CarSession.Matches(c, f)) carList.Items.Add(c);
        carList.EndUpdate();
    }

    void OpenListed() { if (carList.SelectedItem is CarEntry c) OpenCar(c); }

    void OpenFile()
    {
        if (game.OpenFileFilter == null || headless) return;
        using var d = new OpenFileDialog { Filter = game.OpenFileFilter, Title = "Open file" };
        if (d.ShowDialog(this) == DialogResult.OK) OpenPath(d.FileName);
    }

    void OpenPath(string path)
    {
        var e = game.EntryForFile(path);
        if (e != null) { OpenCar(e); return; }
        if (Directory.Exists(path)) OpenDataFolder(path, quiet: false);
        else exportStatus.Text = "Not a file this viewer opens: " + path;
    }

    // ------------------------------------------------------------------ car

    void CloseCar()
    {
        gpu?.Clear();
        session?.Dispose();
        session = null;
    }

    public bool OpenCar(CarEntry entry)
    {
        CarSession s;
        try { s = new CarSession(game, dataFolder ?? "", entry); }
        catch (Exception ex) { exportStatus.Text = $"Opening {entry.Name} failed: {ex.Message}"; return false; }
        CloseCar();
        session = s;
        visibility.ResetMeshes();     // part ticks survive car changes, mesh ticks do not
        selectedKey = null;
        Text = $"{game.WindowTitle} - {entry.Name}";
        filling = true;
        lodBox.Items.Clear();
        foreach (var l in s.Car.Lods) lodBox.Items.Add(l.Label);
        lodBox.SelectedIndex = 0;
        filling = false;
        RebuildPickers();
        try { FillTree(); }
        catch (Exception ex) { exportStatus.Text = $"{entry.Name}: building LOD {s.Lod} failed: {ex.Message}"; }
        FillTextures();
        FrameAll();
        ShowStatus();
        return true;
    }

    void RebuildPickers()
    {
        pickers.SuspendLayout();
        pickers.Controls.Clear(); pickers.RowStyles.Clear();
        optionBoxes.Clear();
        int row = 0;
        void Row(string name, Control c)
        {
            pickers.RowStyles.Add(new RowStyle(SizeType.Absolute, PickerRowHeight));
            var label = new Label { Text = name, ForeColor = Theme.TextMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            pickerTips.SetToolTip(label, name);
            pickers.Controls.Add(label, 0, row);
            pickers.Controls.Add(c, 1, row);
            row++;
        }
        Row("LOD", lodBox);
        if (session != null)
            for (int oi = 0; oi < session.Car.Options.Count; oi++)
            {
                var o = session.Car.Options[oi];
                var box = Combo();
                foreach (var v in o.Values) box.Items.Add(v);
                box.SelectedIndex = Math.Clamp(o.Index, 0, Math.Max(0, o.Values.Count - 1));
                int idx = oi;
                box.SelectedIndexChanged += (_, _) => { if (!filling) ChangeOption(idx, box.SelectedIndex); };
                optionBoxes.Add(box);
                Row(o.Name, box);
            }
        pickers.RowCount = row;
        pickers.ResumeLayout(true);
        pickerHost.Height = Math.Min(row, MaxPickerRows) * PickerRowHeight + pickers.Padding.Vertical + (row > MaxPickerRows ? 2 : 0);
    }

    void ChangeOption(int option, int value)
    {
        if (session == null) return;
        try { session.SetOption(option, value); }
        catch (Exception ex) { exportStatus.Text = "Option failed: " + ex.Message; }
        gpu?.Clear();
        FillTree();
        FillTextures();
        ShowStatus();
        viewport.Invalidate();
    }

    void FillTree()
    {
        filling = true;
        tree.BeginUpdate();
        tree.Nodes.Clear(); groupOf.Clear();
        if (session != null)
        {
            var scene = session.Current;
            AddTreeNodes(tree.Nodes, scene.Root);
            occlusionItem.Visible = scene.HasVertexColors;
        }
        tree.EndUpdate();
        filling = false;
    }

    readonly Dictionary<TreeNode, SceneNode> groupOf = new();

    void AddTreeNodes(TreeNodeCollection into, SceneNode node)
    {
        foreach (var child in node.Children)
        {
            var tn = new TreeNode($"{child.Name}  ({child.AllParts().Sum(p => p.TriangleCount)} tris)") { Tag = null };
            AddTreeNodes(tn.Nodes, child);
            groupOf[tn] = child;
            tn.Checked = tn.Nodes.Cast<TreeNode>().Any(n => n.Checked);
            into.Add(tn);
        }
        foreach (var p in node.Parts)
        {
            var pn = new TreeNode($"{p.Name}  ({p.TriangleCount} tris)") { Tag = p.Key, Checked = visibility.IsShown(p) };
            foreach (var m in p.Meshes)
                pn.Nodes.Add(new TreeNode($"{m.Name}  ({m.TriangleCount} tris, {SceneExport.AlphaText(m.Material)}{(m.Material.Texture != null ? ", " + m.Material.Texture.Name : "")})")
                { Tag = p.MeshKey(m), Checked = visibility.IsTicked(p, m) });
            into.Add(pn);
        }
    }

    void OnAfterCheck(object? sender, TreeViewEventArgs e)
    {
        if (filling || e.Node == null) return;
        filling = true;
        try
        {
            if (e.Node.Tag is string key) visibility.Set(key, e.Node.Checked);
            // a group node (or a part) ticks / unticks what is under it
            if (e.Node.Tag == null || !key_IsMesh(e.Node)) SetChildren(e.Node, e.Node.Checked, false);
        }
        finally { filling = false; }
        ShowStatus();
        viewport.Invalidate();
        static bool key_IsMesh(TreeNode n) => n.Tag is string k && k.Contains(':');
    }

    void SetChildren(TreeNode n, bool on, bool alsoParts)
    {
        foreach (TreeNode c in n.Nodes)
        {
            if (c.Tag is string k && !k.Contains(':')) { c.Checked = on; visibility.Set(k, on); SetChildren(c, on, alsoParts); }
            else if (c.Tag == null) { c.Checked = on; SetChildren(c, on, alsoParts); }
            else if (alsoParts && c.Tag is string mk) { c.Checked = on; visibility.Set(mk, on); }
        }
    }

    void ShowStatus()
    {
        if (session == null) { carStatus.Text = "No car"; triStatus.Text = ""; return; }
        var s = session.Current;
        carStatus.Text = $"{session.Entry.Name} | LOD {s.Lod}";
        triStatus.Text = $"{visibility.ShownTriangles(s):N0} of {s.TriangleCount:N0} triangles shown";
        if (selectedKey != null) triStatus.Text += $" | selected {selectedKey}";
    }

    // ------------------------------------------------------------------ camera

    public void FrameAll()
    {
        if (session == null) return;
        if (!SceneGpu.Bounds(session.Current, (p, m) => visibility.IsShown(p, m), out var mn, out var mx)) { mn = -Vector3.One; mx = Vector3.One; }
        viewport.Camera.Yaw = OrbitCamera.DefaultYaw; viewport.Camera.Pitch = OrbitCamera.DefaultPitch;
        viewport.Camera.Frame(mn, mx);
        viewport.Invalidate();
    }

    public void FrameSelected()
    {
        if (session == null || selectedKey == null) { FrameAll(); return; }
        if (SceneGpu.Bounds(session.Current, (p, m) => p.Key == selectedKey || p.MeshKey(m) == selectedKey, out var mn, out var mx))
        {
            var c = viewport.Camera;
            float yaw = c.Yaw, pitch = c.Pitch;
            c.Frame(mn, mx); c.Yaw = yaw; c.Pitch = pitch;
            c.Distance = Math.Max(c.Distance, 0.3f);
            viewport.Invalidate();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // plain F / S (menu items cannot take a letter without modifier); not while typing in a text box
        if ((keyData == Keys.F || keyData == Keys.S) && ActiveControl is not TextBox && !(ActiveControl is ComboBox { DroppedDown: true }))
        {
            if (keyData == Keys.F) FrameAll(); else FrameSelected();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ------------------------------------------------------------------ textures tab

    void FillTextures()
    {
        texList.BeginUpdate();
        texList.Items.Clear();
        texPreview.Image?.Dispose(); texPreview.Image = null; texInfo.Text = ""; previewed = null; previewedPixels = null;
        try { carTextures = session?.Car.Textures ?? Array.Empty<TextureEntry>(); }
        catch (Exception ex) { carTextures = Array.Empty<TextureEntry>(); texInfo.Text = ex.Message; }
        foreach (var e in carTextures)
            texList.Items.Add(new ListViewItem([e.Name, e.Width > 0 ? $"{e.Width}x{e.Height}" : "", e.Format, e.Info, e.State, e.UsedBy]) { Tag = e });
        texList.EndUpdate();
        tabs[1].button.Text = session == null ? "Textures" : $"Textures ({carTextures.Count})";
    }

    void FillGameTextures()
    {
        var words = gameTexSearch.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        gameTexShown = gameTexAll.Where(t => words.All(w => t.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || t.Info.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        gameTexList.VirtualListSize = gameTexShown.Count;
        gameTexList.Invalidate();
        gameTexInfo.Text = $"{gameTexShown.Count} of {gameTexAll.Count} game textures";
        if (gameTexTab != null) gameTexTab.Text = $"Game textures ({gameTexAll.Count})";
    }

    (int W, int H) previewedSize;   // e.Width/Height, or TextureEntry.PixelSize for rows listed without a size

    void Preview(TextureEntry e, PictureBox box, Label info)
    {
        byte[]? px = null;
        try { px = e.Pixels(); } catch (Exception ex) { info.Text = $"{e.Name}: {ex.Message}"; }
        var (w, h) = px != null && e.PixelSize != null ? e.PixelSize() : (e.Width, e.Height);
        box.Image?.Dispose();
        box.Image = px == null || w <= 0 ? null : ToBitmap(px, w, h);
        previewed = px == null ? null : e; previewedPixels = px; previewedSize = (w, h);
        info.Text = $"{e.Name}: {w}x{h} {e.Format} {e.Info} {e.State}".TrimEnd() + (px == null ? " - not decodable" : " - Ctrl+S saves it as PNG") + (e.UsedBy.Length > 0 ? $"; used by {e.UsedBy}" : "");
    }

    static Bitmap ToBitmap(byte[] rgba, int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var bgra = new byte[w * h * 4];
        for (int i = 0; i + 3 < bgra.Length && i + 3 < rgba.Length; i += 4) { bgra[i] = rgba[i + 2]; bgra[i + 1] = rgba[i + 1]; bgra[i + 2] = rgba[i]; bgra[i + 3] = rgba[i + 3]; }
        for (int y = 0; y < h; y++) Marshal.Copy(bgra, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
        bmp.UnlockBits(data);
        return bmp;
    }

    void SavePreviewed()
    {
        if (previewed == null || previewedPixels == null) { exportStatus.Text = "Select a texture in the Textures tab first."; return; }
        if (headless) return;
        using var d = new SaveFileDialog { Filter = "PNG|*.png", FileName = SceneExport.FileSafe((session?.Car.Name ?? "texture") + "_" + previewed.Name) + ".png", InitialDirectory = settings.Get("ExportFolder") ?? "" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        SceneExport.SavePng(d.FileName, previewedPixels, previewedSize.W, previewedSize.H);
        exportStatus.Text = "Saved " + d.FileName;
    }

    // ------------------------------------------------------------------ exports

    string? AskExportFolder(string title)
    {
        if (headless) return null;
        using var d = new FolderBrowserDialog { Description = title, UseDescriptionForTitle = true, SelectedPath = settings.Get("ExportFolder") ?? "" };
        if (d.ShowDialog(this) != DialogResult.OK) return null;
        settings.Set("ExportFolder", d.SelectedPath);
        return d.SelectedPath;
    }

    /// <summary>Export the opened car: obj, fbx, glb or tex into &lt;folder&gt;\&lt;car&gt;\obj|fbx|gltf|textures.</summary>
    public ExportResult? Export(string kind, string? folder = null)
    {
        if (session == null) { exportStatus.Text = "Open a car first."; return null; }
        folder ??= AskExportFolder($"Export {kind.ToUpperInvariant()}: folder that gets the {session.Car.Name} folder");
        if (folder == null) return null;
        UseWaitCursor = true;
        try
        {
            string carDir = SceneExport.CarFolder(folder, session.Car);
            var s = session;
            var job = new ExportJob
            {
                Car = s.Car, Scene = s.Scene, Visibility = visibility, Tool = game.ToolName,
                Lods = currentLodOnlyItem.Checked ? [s.Lod] : s.Car.Lods.Select(l => l.Index).ToList(),
            };
            var r = kind switch
            {
                "obj" => SceneExport.Obj(job, Path.Combine(carDir, "obj")),
                "fbx" => SceneExport.Fbx(job, Path.Combine(carDir, "fbx")),
                "glb" => SceneExport.Glb(job, Path.Combine(carDir, "gltf")),
                _ => SceneExport.Textures(s.Car, Path.Combine(carDir, "textures")),
            };
            exportStatus.Text = r.ToString();
            return r;
        }
        catch (Exception ex) { exportStatus.Text = $"Export {kind} failed: {ex.Message}"; return null; }
        finally { UseWaitCursor = false; }
    }

    /// <summary>The piece selected in the tree: a group (one file with all its parts), a part, or one material of a part.</summary>
    Piece? SelectedPiece()
    {
        if (session == null || tree.SelectedNode is not { } n) return null;
        if (groupOf.TryGetValue(n, out var g)) return PartsExport.Of(g.Name, g.Frame, g.AllParts(), visibility);
        foreach (var p in session.Current.AllParts())
        {
            if (p.Key == n.Tag as string) return PartsExport.Of(p.Name, p.Frame, [p], visibility);
            if (p.Meshes.FirstOrDefault(m => p.MeshKey(m) == n.Tag as string) is { } mesh) return PartsExport.Of($"{p.Name}_{mesh.Name}", p.Frame, [p], visibility, mesh);
        }
        return null;
    }

    /// <summary>Each shown part of the current LOD, or the selected one, into its own file: &lt;folder&gt;\&lt;car&gt;\parts\obj|fbx|gltf.</summary>
    public ExportResult? ExportParts(string format, bool selected, string? folder = null)
    {
        if (session == null) { exportStatus.Text = "Open a car first."; return null; }
        var s = session;
        var one = selected ? SelectedPiece() : null;
        if (selected && one == null) { exportStatus.Text = "Select a part in the tree first."; return null; }
        folder ??= AskExportFolder($"Export {(one != null ? one.Name : "every part")} as {format.ToUpperInvariant()}: folder that gets the {s.Car.Name} folder");
        if (folder == null) return null;
        UseWaitCursor = true;
        try
        {
            var job = new ExportJob { Car = s.Car, Scene = s.Scene, Visibility = visibility, Tool = game.ToolName, Lods = [s.Lod] };
            var r = PartsExport.Run(job, s.Lod, Path.Combine(SceneExport.CarFolder(folder, s.Car), "parts"), format, one != null ? [one] : PartsExport.All(s.Current, visibility), one == null);
            exportStatus.Text = r.ToString();
            return r;
        }
        catch (Exception ex) { exportStatus.Text = $"Export parts failed: {ex.Message}"; return null; }
        finally { UseWaitCursor = false; }
    }

    void ExportEveryCar() => ExportEveryCar(null);

    /// <summary>Every car of the list as it is filtered (all cars when the filter leaves none), all formats, on a worker
    /// thread with progress and cancel (the same command again stops it after the current car).</summary>
    public void ExportEveryCar(string? outDir)
    {
        if (exportThread != null) { exportCancel = true; exportStatus.Text = "Stopping after the current car..."; return; }
        if (dataFolder == null || cars.Count == 0) { exportStatus.Text = "Open a game folder first."; return; }
        var list = carList.Items.Cast<CarEntry>().ToList();
        if (list.Count == 0) list = cars;
        outDir ??= AskExportFolder($"Export every listed car ({list.Count}, OBJ + FBX + glb): output folder");
        if (outDir == null) return;
        exportCancel = false;
        exportAllItem.Text = "Stop exporting every car"; exportAllButton.Text = "Stop";
        progress.Visible = true; progress.Maximum = list.Count; progress.Value = 0;
        string folder = dataFolder;
        exportThread = new Thread(() =>
        {
            string summary;
            try
            {
                summary = ExportAll.Run(game, folder, list, outDir, ExportAll.Formats,
                    p => BeginInvoke(() => { progress.Value = Math.Min(p.Done, progress.Maximum); exportStatus.Text = $"Exporting {p.Done}/{p.Total}: {p.Car} (ok {p.Ok}, problems {p.Failed})"; }),
                    () => exportCancel);
            }
            catch (Exception ex) { summary = "Export every car failed: " + ex.Message; }
            try
            {
                BeginInvoke(() =>
                {
                    exportThread = null; progress.Visible = false;
                    exportAllItem.Text = "Export every car..."; exportAllButton.Text = "All cars";
                    exportStatus.Text = summary.Split('\n')[0] + " - see export_all.txt";
                });
            }
            catch (InvalidOperationException) { }
        }) { IsBackground = true, Name = "export every car" };
        exportThread.Start();
    }

    void SaveSettings()
    {
        if (headless) return;
        settings.Save();
    }

    // ------------------------------------------------------------------ --ui-check

    /// <summary>The whole window drawn to a PNG (DrawToBitmap, no screen capture), with the 3D view rendered off screen into
    /// its place (a swap chain does not draw into DrawToBitmap).</summary>
    public void SaveWindowPng(string path)
    {
        using var bmp = new Bitmap(Width, Height);
        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
        if (viewport.Visible)
            using (var view = viewport.RenderBitmap())
                if (view != null)
                {
                    var at = PointToScreen(Point.Empty);
                    var v = viewport.PointToScreen(Point.Empty);
                    int bx = (Width - ClientSize.Width) / 2;
                    int by = Height - ClientSize.Height - bx;
                    using var g = Graphics.FromImage(bmp);
                    g.DrawImage(view, v.X - at.X + bx, v.Y - at.Y + by);
                }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        bmp.Save(path, ImageFormat.Png);
    }

    /// <summary>Exercise the real window: open the car, LODs, pickers, tree, tabs, toolbar/menu toggles; returns the report.</summary>
    public string UiCheck(string carSearch, string pngPath)
    {
        var r = new List<string>();
        void Pump() { for (int i = 0; i < 5; i++) Application.DoEvents(); }
        void Check(bool ok, string what) => r.Add((ok ? "OK   " : "FAIL ") + what);
        Pump();
        r.Add($"window {Width}x{Height}, title \"{Text}\", renderer {(viewport.Renderer == null ? "NONE: " + viewport.RendererError : viewport.Renderer.Software ? "WARP" : "hardware")}");
        r.Add($"data folder {dataFolder ?? "-"}: {cars.Count} cars, group combo {(groupBox.Visible ? $"visible ({groupBox.Items.Count} entries)" : "hidden")}");
        Check(menu.Items.Count == 2 && menu.Items[0].Text == "&File" && menu.Items[1].Text == "&View", "menu bar File, View");
        r.Add("  File: " + string.Join(" | ", ((ToolStripMenuItem)menu.Items[0]).DropDownItems.Cast<ToolStripItem>().Where(i => i is not ToolStripSeparator && i.Available).Select(i => i.Text + (i is ToolStripMenuItem m && m.ShortcutKeys != Keys.None ? $" [{TypeDescriptorKeys(m.ShortcutKeys)}]" : ""))));
        r.Add("  View: " + string.Join(" | ", ((ToolStripMenuItem)menu.Items[1]).DropDownItems.Cast<ToolStripItem>().Where(i => i is not ToolStripSeparator && i.Available).Select(i => i.Text + (i is ToolStripMenuItem m && m.ShortcutKeys != Keys.None ? $" [{TypeDescriptorKeys(m.ShortcutKeys)}]" : m2(i)))));
        static string m2(ToolStripItem i) => i is ToolStripMenuItem m && m.ShortcutKeyDisplayString != null ? $" [{m.ShortcutKeyDisplayString}]" : "";
        r.Add("  Toolbar: " + string.Join(" ", toolbar.Items.Cast<ToolStripItem>().Select(i => i is ToolStripSeparator ? "|" : i.Text)));

        // panel order, top to bottom, and nothing clipped
        var order = new (string name, Control c)[] { ("group combo", groupBox), ("search", search), ("car list", carList), ("pickers", pickers), ("parts label", partsLabel), ("part tree", tree) }
            .Where(x => x.c.Visible).Select(x => (x.name, y: x.c.PointToScreen(Point.Empty).Y, x.c)).ToList();
        Check(order.Select(o => o.y).SequenceEqual(order.Select(o => o.y).OrderBy(y => y)), "left panel order: " + string.Join(" > ", order.Select(o => o.name)));
        foreach (var (name, _, c) in order) Check(c.Width > 40 && c.Height > 10, $"{name} size {c.Width}x{c.Height}");
        Check(Clipped(this).Count == 0, "no control outside its parent" + (Clipped(this).Count > 0 ? ": " + string.Join(", ", Clipped(this).Take(6)) : ""));

        search.Text = carSearch; Pump();
        r.Add($"search '{carSearch}': {carList.Items.Count} listed");
        Check(carList.Items.Count > 0, "car found by the search");
        if (carList.Items.Count > 0)
        {
            carList.SelectedIndex = 0;
            Check(OpenCar((CarEntry)carList.SelectedItem!), $"opened {((CarEntry)carList.SelectedItem!).Name}");
            Pump();
        }
        if (session != null)
        {
            var car = session.Car;
            r.Add($"LODs {car.Lods.Count}: {string.Join(" | ", car.Lods.Select(l => l.Label))}; options: {string.Join("; ", car.Options.Select(o => $"{o.Name} ({o.Values.Count})"))}");
            r.Add($"tree: {tree.Nodes.Count} top nodes, {CountNodes(tree.Nodes)} in all; status: {carStatus.Text} | {triStatus.Text}");
            if (car.Lods.Count > 1)
            {
                lodBox.SelectedIndex = 1; Pump();
                Check(session.Lod == car.Lods[1].Index, $"LOD picker -> {car.Lods[1].Label}: {triStatus.Text}, tree {tree.Nodes.Count} top nodes");
                lodBox.SelectedIndex = 0; Pump();
            }
            for (int i = 0; i < optionBoxes.Count; i++)
                if (optionBoxes[i].Items.Count > 1)
                {
                    int before = car.Options[i].Index;
                    optionBoxes[i].SelectedIndex = (before + 1) % optionBoxes[i].Items.Count; Pump();
                    Check(car.Options[i].Index != before, $"picker {car.Options[i].Name} -> {((OptionValue)optionBoxes[i].SelectedItem!).Label}");
                    optionBoxes[i].SelectedIndex = before; Pump();
                }
            if (tree.Nodes.Count > 0)
            {
                // a part hidden by default (PGR overlays, broken lamps) would make the untick check meaningless: take the first one shown
                var shownKeys = session.Current.AllParts().Where(p => p.Meshes.Any(m => m.TriangleCount > 0 && visibility.IsShown(p, m))).Select(p => p.Key).ToHashSet();
                var n = shownKeys.Select(k => FindNode(tree.Nodes, k)).FirstOrDefault(x => x != null) ?? FirstPart(tree.Nodes);
                if (n != null)
                {
                    int shown = visibility.ShownTriangles(session.Current);
                    n.Checked = false; Pump();
                    int after = visibility.ShownTriangles(session.Current);
                    Check(after < shown, $"untick {n.Text}: {shown} -> {after} triangles shown");
                    if (car.Lods.Count > 1)
                    {
                        lodBox.SelectedIndex = 1; Pump();
                        var again = FindNode(tree.Nodes, (string)n.Tag!);
                        // a part may not exist in the second LOD (GT: hq body with one level -> LOD 1 = race body file)
                        if (again == null) r.Add($"skip: {n.Tag} not in {car.Lods[1].Label}, tick carry not testable here");
                        else Check(!again.Checked, $"tick of {n.Tag} kept on {car.Lods[1].Label}");
                        lodBox.SelectedIndex = 0; Pump();
                    }
                    FindNode(tree.Nodes, (string)n.Tag!)!.Checked = true; Pump();
                    Check(visibility.ShownTriangles(session.Current) == shown, "ticked again: all shown");
                    tree.SelectedNode = FindNode(tree.Nodes, (string)n.Tag!); Pump();
                    Check(selectedKey == (string)n.Tag!, $"selected {selectedKey}");
                    FrameSelected(); FrameAll(); Pump();
                }
            }
            // toggles: menu and toolbar in sync
            foreach (var (key, t) in toggles.ToList())
            {
                if (t.button == null) continue;
                bool was = t.item.Checked;
                t.button.PerformClick(); Pump();
                bool synced = t.item.Checked == !was && t.button.Checked == !was;
                t.item.PerformClick(); Pump();
                Check(synced && t.item.Checked == was && t.button.Checked == was, $"toggle {t.item.Text}: toolbar and menu in sync");
            }
            int aaWas = viewport.Renderer?.Antialiasing ?? 4;
            SetAntialiasing(2); Pump();
            string aa2 = aaButton.Text ?? "";
            SetAntialiasing(aaWas); Pump();
            Check(aa2 == "AA 2x" || aa2 == "AA off", $"antialiasing 2x -> {aa2}, back to {aaButton.Text}");
            // the window's export commands (same code as the menu, folder given instead of the dialog)
            string exportDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(pngPath))!, "ui_export");
            foreach (var kind in new[] { "obj", "fbx", "glb", "tex" })
            {
                var res = Export(kind, exportDir);
                Check(res != null && res.Ok, $"File > Export {kind}: {res?.ToString() ?? exportStatus.Text}");
            }
            foreach (var kind in ExportAll.Formats)
            {
                var res = ExportParts(kind, false, exportDir);
                Check(res != null && res.Ok && res.Triangles == visibility.ShownTriangles(session!.Current), $"File > Export parts as separate files, {kind}: {res?.ToString() ?? exportStatus.Text}");
            }
            if (tree.Nodes.Count > 0)
            {
                tree.SelectedNode = tree.Nodes[^1]; Pump();
                var res = ExportParts("glb", true, exportDir);
                Check(res != null && res.Ok && res.Files == 1, $"File > Export the selected part ({tree.Nodes[^1].Text}): {res?.ToString() ?? exportStatus.Text}");
            }
            ExportEveryCar(Path.Combine(exportDir, "every_car"));
            var until = DateTime.Now.AddSeconds(600);
            while (exportThread != null && DateTime.Now < until) { Pump(); Thread.Sleep(50); }
            Pump();
            Check((exportStatus.Text ?? "").Contains("with problems 0"), "File > Export every car (listed cars): " + exportStatus.Text);
            SelectTab(1); Pump();
            r.Add($"Textures tab: {texList.Items.Count} rows");
            if (texList.Items.Count > 0)
            {
                int pick = Enumerable.Range(0, texList.Items.Count).FirstOrDefault(i => texList.Items[i].Tag is TextureEntry e && e.Width >= 64);
                texList.Items[pick].Selected = true; Pump();
                Check(texPreview.Image != null || texInfo.Text.Contains("not decodable"), "texture preview: " + texInfo.Text);
            }
            SaveWindowPng(Path.ChangeExtension(pngPath, null) + "_textures.png");
            if (gameTexTab != null)
            {
                SelectTab(2); Pump(); r.Add($"Game textures tab: {gameTexInfo.Text}");
                if (gameTexShown.Count > 0)   // preview of the first row + window PNG of the tab (added with the TDU2 port)
                {
                    gameTexList.SelectedIndices.Clear(); gameTexList.SelectedIndices.Add(0); Pump();
                    Check(gameTexPreview.Image != null || gameTexInfo.Text.Contains("not decodable"), "game texture preview: " + gameTexInfo.Text);
                    SaveWindowPng(Path.ChangeExtension(pngPath, null) + "_gametextures.png");
                }
            }
            SelectTab(0);
            tree.SelectedNode = null; selectedKey = null; ShowStatus(); FrameAll(); Pump();
        }
        SaveWindowPng(pngPath);
        r.Add($"window saved: {pngPath} (+ _textures.png)");
        r.Add($"result: {r.Count(l => l.StartsWith("FAIL"))} FAIL");
        return string.Join(Environment.NewLine, r);
    }

    static string TypeDescriptorKeys(Keys k) => new KeysConverter().ConvertToString(k) ?? k.ToString();
    static int CountNodes(TreeNodeCollection n) => n.Cast<TreeNode>().Sum(x => 1 + CountNodes(x.Nodes));
    static TreeNode? FirstPart(TreeNodeCollection n) { foreach (TreeNode x in n) { if (x.Tag is string k && !k.Contains(':')) return x; var c = FirstPart(x.Nodes); if (c != null) return c; } return null; }
    static TreeNode? FindNode(TreeNodeCollection n, string key) { foreach (TreeNode x in n) { if (x.Tag as string == key) return x; var c = FindNode(x.Nodes, key); if (c != null) return c; } return null; }

    static List<string> Clipped(Control root)
    {
        var bad = new List<string>();
        void Walk(Control c)
        {
            foreach (Control k in c.Controls)
            {
                if (!k.Visible) continue;
                if (c is not SplitterPanel && c is not ScrollableControl { AutoScroll: true } && (k.Right > c.ClientSize.Width + 1 || k.Bottom > c.ClientSize.Height + 1 || k.Left < -1 || k.Top < -1))
                    bad.Add($"{k.GetType().Name}({k.Text})");
                Walk(k);
            }
        }
        Walk(root);
        return bad;
    }

    /// <summary>Open the data folder and a car without the window shown (for --ui-check).</summary>
    public bool HasCars => cars.Count > 0;
}
