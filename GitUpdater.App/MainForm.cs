using System.Diagnostics;
using GitUpdater.Core;

namespace GitUpdater.App;

public sealed class MainForm : ThemedForm
{
    private const string PullColumn = "Pull";
    private const string NameColumn = "Nombre";
    private readonly ToolStripMenuItem _miShowPath = new("Mostrar ruta") { CheckOnClick = true };
    private Dictionary<string, string> _names = new();
    private Font? _nameFont;
    private const string PushColumn = "Push";
    private const string DateFormat = "dd/MM/yyyy HH:mm";
    private const string ServerColumn = "Servidor", ChangesColumn = "Cambios", OtherColumn = "OtrasRamas", FolderColumn = "Carpeta",
        LastCommitColumn = "UltCommit", LastTagColumn = "UltTag";
    private readonly ToolStripMenuItem _miColumns = new("Columnas");
    private readonly ContextMenuStrip _columnMenu = new();

    private readonly AppController _c;

    private readonly Button _run = new() { Text = "Actualizar ahora", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
    private readonly Button _check = new() { Text = "Comprobar", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
    private readonly Button _pushAll = new() { Text = "Subir pendientes…", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
    private readonly ToolStripMenuItem _clone = new("Clonar…");
    private readonly ToolStripMenuItem _newRepo = new("Nuevo…");
    private readonly ToolStripMenuItem _consoleToggle = new("Consola") { CheckOnClick = true, ShortcutKeyDisplayString = "Ctrl+Ñ" };
    private readonly ToolStripMenuItem _miOnlyAttention = new("Solo lo que necesita atención") { CheckOnClick = true };
    private readonly ConsolePanel _console = new() { Dock = DockStyle.Bottom, Height = 220 };
    private readonly Splitter _consoleSplitter = new() { Dock = DockStyle.Bottom, Height = 5, MinExtra = 120, MinSize = 80 };
    private readonly ToolStripMenuItem _news = new("Novedades…");
    private readonly ToolStripMenuItem _explore = new("Explorar remoto…");
    private readonly ToolStripMenuItem _help = new("Ayuda") { ShortcutKeyDisplayString = "F1" };
    private readonly ToolStripMenuItem _about = new("Información");
    private readonly ToolStripMenuItem _logs = new("Registros…");
    private readonly ToolStripMenuItem _updates = new("Buscar actualizaciones de git y .NET…");
    private readonly Button _cancel = new() { Text = "Cancelar", AutoSize = true, Enabled = false, Padding = new Padding(8, 2, 8, 2) };
    private readonly ToolStripMenuItem _settings = new("Ajustes…");
    private readonly CheckBox _onlyAttention = new() { Text = "Solo lo que necesita atención", AutoSize = true, Margin = new Padding(16, 7, 0, 0) };
    private readonly TextBox _search = new() { Width = 280, PlaceholderText = "Buscar repositorio o rama…  (Ctrl+F)", Margin = new Padding(3, 5, 3, 3) };
    private readonly ThemedProgress _bar = new() { Dock = DockStyle.Fill, Visible = false, Style = ProgressBarStyle.Continuous };
    // El hueco de la barra está siempre: si apareciera y desapareciera con ella, todo lo de abajo daría un salto.
    private readonly Panel _barSlot = new() { Dock = DockStyle.Top, Height = 6 };
    private readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0) };

    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _grid = new();
    // Servidor, visibilidad y protocolo de cada remoto: se piden al elegir un repositorio o dejar el ratón encima.
    private readonly Dictionary<string, List<RemoteInfo>?> _remoteInfo = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Visibility?> _seen = new();
    // La celda «Estado» hace de barra de progreso mientras se trabaja con su repositorio.
    private readonly System.Windows.Forms.Timer _activityTick = new() { Interval = 50 };
    private int _activityPhase;
    private bool _wasActive;
    private readonly ToolTip _peek = new();
    private readonly System.Windows.Forms.Timer _peekDelay = new() { Interval = 450 };
    private RepoResult? _hovered;
    private bool _peeking;
    private readonly TextBox _detail = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = SystemColors.Window };
    private readonly Panel _detailPanel = new() { Dock = DockStyle.Bottom, Height = 150 };
    private readonly LinkLabel _changes = new() { Dock = DockStyle.Top, Height = 24, Padding = new Padding(4, 4, 4, 0), AutoEllipsis = true, UseMnemonic = false, Visible = false };
    private readonly SplitContainer _detailSplit = new() { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, Panel2Collapsed = true };
    private readonly CommitList _commits = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
    private string _commitsOf = "";
    private readonly Splitter _detailSplitter = new() { Dock = DockStyle.Bottom, Height = 5, MinExtra = 90, MinSize = 50 };
    private readonly ListView _history = new() { View = View.Details, FullRowSelect = true, HideSelection = false, Dock = DockStyle.Fill, MultiSelect = false };
    private readonly TextBox _historyDetail = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, BackColor = SystemColors.Window };

    private readonly ContextMenuStrip _menu = new();
    private readonly List<ToolStripItem> _singleOnly = new();
    private readonly ToolStripMenuItem _miPush = new("Subir (push)…");
    private readonly ToolStripMenuItem _miCommit = new("Hacer commit…");
    private readonly ToolStripMenuItem _miRemote = new("Asignar / cambiar repositorio remoto…");
    private readonly ToolStripMenuItem _miStash = new("Guardar mis cambios (stash), hacer pull y devolverlos…");
    private readonly ToolStripMenuItem _miMerge = new("Fusionar con el remoto (merge)…");
    private readonly ToolStripMenuItem _miBranch = new("Elegir otra rama remota…");
    private readonly ToolStripMenuItem _miLoginNow = new("Iniciar sesión…"); // en «Resolver», cuando fallan las credenciales
    private readonly ToolStripMenuItem _miLogin = new("Iniciar sesión / probar acceso…");
    private readonly ToolStripMenuItem _miCopyCmd = new("Copiar comando sugerido");

    private List<RunRecord> _runs = new();

    public MainForm(AppController controller)
    {
        _c = controller;

        Text = "GitUpdater";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1120, 660);
        MinimumSize = new Size(820, 460);

        BuildLayout();
        BuildGrid();
        BuildMenu();
        BuildHistory();
        WireEvents();
        RestoreLayout();

        ReloadGrid();
        ReloadHistory();
        UpdateStatusText();
    }

    // ── Construcción de la ventana ───────────────────────────────────────────────

    private void BuildLayout()
    {
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 8, 8, 6), WrapContents = true };
        top.Controls.AddRange(new Control[] { _run, _check, _pushAll, _cancel });

        // Lo diario queda en los botones; el resto, en los menús.
        var menuBar = new MenuStrip { Dock = DockStyle.Top, BackColor = SystemColors.Control };
        ToolStripMenuItem Menu(string text, params ToolStripItem[] items) => new(text, null, items);
        menuBar.Items.AddRange(new ToolStripItem[]
        {
            Menu("&Repositorio", _newRepo, _clone, _explore),
            Menu("&Ver", _consoleToggle, _logs, _news, new ToolStripSeparator(), _miOnlyAttention, _miShowPath, _miColumns),
            Menu("&Herramientas", _settings),
            Menu("A&yuda", _help, _updates, new ToolStripSeparator(), _about),
        });

        var repos = new TabPage("Repositorios");
        var filters = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        filters.Controls.AddRange(new Control[] { _search, _onlyAttention });
        // El divisor cambia el alto del detalle; la lista ocupa el resto.
        repos.Controls.Add(_grid);
        repos.Controls.Add(_detailSplitter);
        _commits.Columns.Add("Commit", 75);
        _commits.Columns.Add("Fecha", 115);
        _commits.Columns.Add("Mensaje", 300);
        _commits.Columns.Add("", 90);
        _detailSplit.Panel1.Controls.Add(_detail);
        _detailSplit.Panel1.Controls.Add(_changes); // después del texto: queda encima
        _detailSplit.Panel2.Controls.Add(_commits);
        _detailPanel.Controls.Add(_detailSplit);
        _detailSplit.HandleCreated += (_, _) => _detailSplit.SplitterDistance = Math.Max(200, _detailSplit.Width * 9 / 20);
        repos.Controls.Add(_detailPanel);
        repos.Controls.Add(filters);

        var hist = new TabPage("Historial");
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
        split.Panel1.Controls.Add(_history);
        split.Panel2.Controls.Add(_historyDetail);
        hist.Controls.Add(split);
        hist.HandleCreated += (_, _) => split.SplitterDistance = Math.Max(100, split.Width / 2);

        _tabs.TabPages.Add(repos);
        _tabs.TabPages.Add(hist);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 26 };
        bottom.Controls.Add(_status);

        _console.Visible = _consoleSplitter.Visible = _consoleToggle.Checked = _c.Settings.ConsoleVisible;
        _console.ShowDetail = _c.Settings.ConsoleDetail;

        // El orden importa: lo último que se añade se acopla más afuera. La consola queda entre las pestañas y la línea de estado.
        Controls.Add(_tabs);
        Controls.Add(_consoleSplitter);
        Controls.Add(_console);
        Controls.Add(bottom);
        _barSlot.Controls.Add(_bar);
        Controls.Add(_barSlot);
        Controls.Add(top);
        Controls.Add(menuBar);
        MainMenuStrip = menuBar;

        new ToolTip().SetToolTip(_check, "Consulta el servidor y cuenta los commits por subir y por bajar, sin cambiar nada");
        new ToolTip().SetToolTip(_pushAll, "Sube los commits que aún no están en el servidor (te enseña antes qué se va a enviar)");
    }

    // ── Tamaño de la ventana y de las columnas ───────────────────────────────────

    private void RestoreLayout()
    {
        var s = _c.Settings;
        if (s.WindowWidth > 0 && s.WindowHeight > 0)
        {
            var screen = Screen.PrimaryScreen?.WorkingArea.Size ?? new Size(1920, 1080);
            Size = new Size(Math.Clamp(s.WindowWidth, MinimumSize.Width, Math.Max(MinimumSize.Width, screen.Width)),
                            Math.Clamp(s.WindowHeight, MinimumSize.Height, Math.Max(MinimumSize.Height, screen.Height)));
        }
        if (s.WindowMaximized) WindowState = FormWindowState.Maximized;

        // Altos de los paneles, sin dejar que se coman la pantalla si se guardaron en un monitor mayor.
        var half = (Screen.PrimaryScreen?.WorkingArea.Height ?? 1080) / 2;
        if (s.DetailHeight > 0) _detailPanel.Height = Math.Clamp(s.DetailHeight, 50, half);
        if (s.ConsoleHeight > 0) _console.Height = Math.Clamp(s.ConsoleHeight, 80, half);

        foreach (DataGridViewColumn column in _grid.Columns)
        {
            // Las que se estiran al principio se restauran después, en ReleaseColumns.
            if (column.AutoSizeMode == DataGridViewAutoSizeColumnMode.Fill) continue;
            if (!s.ColumnWidths.TryGetValue(column.Name, out var width) || width <= 0) continue;
            column.Width = (int)Math.Clamp(width, column.MinimumWidth, 2000);
        }
    }

    // Ruta, Detalle y Avisos se guardan aparte: antes se guardaba su proporción con el nombre a secas.
    private static bool Stretches(string column) => column is "Repo" or "Detalle" or "Avisos";

    private static string WidthKey(string column) => Stretches(column) ? column + "#px" : column;

    /// <summary>
    /// Al mostrarse la ventana, las columnas que se han repartido el sitio libre pasan a tener un ancho propio:
    /// mientras se estiran solas, no hay forma de dejarlas como uno quiere.
    /// </summary>
    private void ReleaseColumns()
    {
        var stretched = _grid.Columns.Cast<DataGridViewColumn>().Where(c => c.AutoSizeMode == DataGridViewAutoSizeColumnMode.Fill)
            .Select(c => (Column: c, c.Width)).ToList(); // los anchos se leen antes de soltar ninguna
        foreach (var (column, shared) in stretched)
        {
            column.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            column.MinimumWidth = 20;
            column.Width = _c.Settings.ColumnWidths.TryGetValue(WidthKey(column.Name), out var width) && width > 0
                ? (int)Math.Clamp(width, 20, 2000) : shared;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ReleaseColumns();
    }

    private void SaveLayout()
    {
        // Si la ventana no se ha llegado a mostrar, las que se estiran conservan lo que ya había guardado.
        var columns = _c.Settings.ColumnWidths.Where(p => p.Key.EndsWith("#px")).ToDictionary(p => p.Key, p => p.Value);
        foreach (DataGridViewColumn c in _grid.Columns)
            if (c.AutoSizeMode != DataGridViewAutoSizeColumnMode.Fill) columns[WidthKey(c.Name)] = c.Width;
        var size = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
        _c.SaveLayout(size, WindowState == FormWindowState.Maximized, columns, _detailPanel.Height, _console.Height);
    }

    // Se guarda también al cerrar a la bandeja (la ventana solo se oculta) y al salir.
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        SaveLayout();
        base.OnFormClosing(e);
    }

    private void BuildGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.ReadOnly = true;
        _grid.RowHeadersVisible = false;
        _grid.MultiSelect = true;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.BackgroundColor = SystemColors.Window;
        _grid.BorderStyle = BorderStyle.None;
        _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;

        var center = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter };
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Estado", HeaderText = "Estado", Width = 160 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Repo", HeaderText = "Ruta", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 38, MinimumWidth = 90 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rama", HeaderText = "Rama", Width = 110 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Subir", HeaderText = "Por subir", Width = 66, DefaultCellStyle = center, HeaderCell = { ToolTipText = "Commits locales que el servidor aún no tiene" } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Bajar", HeaderText = "Por bajar", Width = 66, DefaultCellStyle = center, HeaderCell = { ToolTipText = "Commits del servidor que aún no tienes" } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = PullColumn, HeaderText = "Último pull", Width = 120, HeaderCell = { ToolTipText = "Fecha del último pull que descargó cambios" } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Detalle", HeaderText = "Detalle", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 38, MinimumWidth = 90 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Avisos", HeaderText = "Avisos", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 24, MinimumWidth = 70 });

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = PushColumn, HeaderText = "Último push", Width = 120, DisplayIndex = _grid.Columns[PullColumn]!.Index + 1, HeaderCell = { ToolTipText = "Fecha del último push hecho desde este equipo" } });

        // Solo el nombre de la carpeta, delante de la ruta.
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = NameColumn, HeaderText = "Repositorio", Width = 180, DisplayIndex = _grid.Columns["Repo"]!.Index });
        _grid.Columns["Repo"]!.Visible = _miShowPath.Checked = _c.Settings.ShowPath;

        // Columnas opcionales: no salen hasta que se piden (clic derecho en la cabecera o Ver > Columnas).
        var right = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter };
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = ServerColumn, HeaderText = "Servidor", Width = 120, HeaderCell = { ToolTipText = "Dónde está el repositorio: GitHub, GitLab…" } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = ChangesColumn, HeaderText = "Sin guardar", Width = 80, DefaultCellStyle = right, HeaderCell = { ToolTipText = "Archivos con cambios que aún no están en un commit" } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = OtherColumn, HeaderText = "Otras ramas", Width = 90, DefaultCellStyle = right, HeaderCell = { ToolTipText = "Commits por subir en ramas distintas de la actual" } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = FolderColumn, HeaderText = "Carpeta", Width = 140, HeaderCell = { ToolTipText = "La carpeta que contiene el repositorio" } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = LastCommitColumn, HeaderText = "Último commit", Width = 280, HeaderCell = { ToolTipText = "Fecha y asunto del último commit de la rama actual" } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = LastTagColumn, HeaderText = "Último tag", Width = 90, HeaderCell = { ToolTipText = "El tag más reciente de la rama actual" } });

        // Las columnas se reordenan arrastrando la cabecera, y el orden se recuerda.
        _grid.AllowUserToOrderColumns = true;
        var position = 0;
        var saved = _c.Settings.ColumnOrder.ToList();
        // Un orden guardado antes de que existiera el nombre lo dejaría al final: va delante de la ruta.
        if (saved.Count > 0 && !saved.Contains(NameColumn) && saved.IndexOf("Repo") is var at and >= 0) saved.Insert(at, NameColumn);
        foreach (var name in saved)
            if (_grid.Columns[name] is { } column) column.DisplayIndex = position++;
        // Las opcionales que no estaban en un orden guardado van junto a lo que se parece.
        void Place(string name, string after)
        {
            if (saved.Contains(name) || _grid.Columns[name] is not { } column || _grid.Columns[after] is not { } anchor) return;
            column.DisplayIndex = anchor.DisplayIndex + (column.DisplayIndex > anchor.DisplayIndex ? 1 : 0);
        }
        Place(ServerColumn, "Rama");
        Place(FolderColumn, "Repo");
        Place(ChangesColumn, "Bajar");
        Place(OtherColumn, ChangesColumn);
        Place(LastCommitColumn, PushColumn);
        Place(LastTagColumn, LastCommitColumn);
        ApplyColumns();
        _grid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            FillColumnMenu(_columnMenu.Items);
            _columnMenu.Show(Cursor.Position);
        };
        _miColumns.DropDownItems.Add(new ToolStripMenuItem("-"));
        _miColumns.DropDownOpening += (_, _) => FillColumnMenu(_miColumns.DropDownItems);
        _grid.ColumnDisplayIndexChanged += (_, _) =>
            _c.SaveColumnOrder(_grid.Columns.Cast<DataGridViewColumn>().OrderBy(c => c.DisplayIndex).Select(c => c.Name).ToList());

        // Las fechas y los números se ordenan como tales, no como texto.
        _grid.SortCompare += (_, e) =>
        {
            var a = _grid.Rows[e.RowIndex1].Tag as RepoResult;
            var b = _grid.Rows[e.RowIndex2].Tag as RepoResult;
            switch (e.Column.Name)
            {
                case PullColumn: e.SortResult = Nullable.Compare(a?.PulledAt, b?.PulledAt); break;
                case PushColumn: e.SortResult = Nullable.Compare(a?.PushedAt, b?.PushedAt); break;
                case "Subir": e.SortResult = (a?.Ahead ?? 0).CompareTo(b?.Ahead ?? 0); break;
                case ChangesColumn: e.SortResult = (a?.ChangedFiles.Count ?? 0).CompareTo(b?.ChangedFiles.Count ?? 0); break;
                case OtherColumn: e.SortResult = (a?.OtherUnpushed.Sum(x => x.Count) ?? 0).CompareTo(b?.OtherUnpushed.Sum(x => x.Count) ?? 0); break;
                case LastCommitColumn: e.SortResult = Nullable.Compare(a?.LastCommitAt, b?.LastCommitAt); break;
                case "Bajar": e.SortResult = (a?.Behind ?? 0).CompareTo(b?.Behind ?? 0); break;
                default: return;
            }
            e.Handled = true;
        };
    }

    // ── Qué columnas se ven ──────────────────────────────────────────────────────

    /// <summary>Lo que ofrece el menú de columnas, para las pruebas: «[x] Estado | [ ] Servidor…».</summary>
    public string ColumnChoices()
    {
        using var menu = new ContextMenuStrip();
        FillColumnMenu(menu.Items);
        return string.Join(" | ", menu.Items.OfType<ToolStripMenuItem>().Select(i => (i.Checked ? "[x] " : "[ ] ") + i.Text));
    }

    /// <summary>Marca o desmarca una columna del menú, como si se pulsara.</summary>
    public void ToggleColumn(string text)
    {
        using var menu = new ContextMenuStrip();
        FillColumnMenu(menu.Items);
        menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text == text).PerformClick();
    }

    private HashSet<string> HiddenColumns() => (_c.Settings.HiddenColumns ?? AppSettings.DefaultHiddenColumns.ToList()).ToHashSet();

    private void ApplyColumns()
    {
        var hidden = HiddenColumns();
        foreach (DataGridViewColumn column in _grid.Columns)
            if (column.Name is not ("Repo" or NameColumn)) column.Visible = !hidden.Contains(column.Name);
    }

    /// <summary>Una casilla por columna, en el orden en que están en pantalla (la ruta se maneja con «Mostrar ruta»).</summary>
    private void FillColumnMenu(ToolStripItemCollection items)
    {
        items.Clear();
        foreach (var column in _grid.Columns.Cast<DataGridViewColumn>().Where(c => c.Name != NameColumn).OrderBy(c => c.DisplayIndex))
        {
            var name = column.Name;
            var item = new ToolStripMenuItem(column.HeaderText.Replace("&", "&&")) { Checked = name == "Repo" ? _miShowPath.Checked : column.Visible, CheckOnClick = false };
            item.Click += (_, _) =>
            {
                if (name == "Repo") { _miShowPath.Checked = !_miShowPath.Checked; return; }
                var hidden = HiddenColumns();
                if (!hidden.Remove(name)) hidden.Add(name);
                _c.SaveHiddenColumns(hidden.ToList());
                ApplyColumns();
            };
            items.Add(item);
        }
        items.Add(new ToolStripSeparator());
        var reset = new ToolStripMenuItem("Restablecer las columnas visibles");
        reset.Click += (_, _) =>
        {
            _c.SaveHiddenColumns(null);
            _miShowPath.Checked = true;
            ApplyColumns();
        };
        items.Add(reset);
    }

    private void BuildMenu()
    {
        T Single<T>(T item) where T : ToolStripItem { _singleOnly.Add(item); return item; }

        var explore = Single(new ToolStripMenuItem("Abrir en el explorador (editar y commit)"));
        explore.Click += (_, _) => WithSelected(r => OpenWorkspace(r.Path));
#if !FULL
        explore.Visible = false;
#endif
        var open = Single(new ToolStripMenuItem("Abrir carpeta"));
        open.Click += (_, _) => WithSelected(r => Shell.OpenFolder(r.Path));
        var term = Single(new ToolStripMenuItem("Abrir terminal aquí"));
        term.Click += (_, _) => WithSelected(r => Shell.OpenTerminal(r.Path));
        var code = Single(new ToolStripMenuItem("Abrir en Visual Studio Code"));
        code.Click += (_, _) => WithSelected(r =>
        {
            if (!Shell.OpenVsCode(r.Path))
                MessageBox.Show(this, "No se ha encontrado Visual Studio Code (el comando 'code' no está en el PATH).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
        var web = Single(new ToolStripMenuItem("Abrir en la web (GitHub, GitLab…)"));
        web.Click += async (_, _) => await WithSelectedAsync(OpenWebAsync);
        var copyPath = Single(new ToolStripMenuItem("Copiar ruta"));
        copyPath.Click += (_, _) => WithSelected(r => Clipboard.SetText(r.Path));
        Single(_miCopyCmd).Click += (_, _) => WithSelected(r => Clipboard.SetText(r.SuggestedCommand));

        var browse = Single(new ToolStripMenuItem("Ver historial y README…"));
        browse.Click += (_, _) => WithSelected(r => OpenBrowser(git => RepoBrowser.Local(git, r.Path)));

        var refs = Single(new ToolStripMenuItem("Ramas y tags…"));
        refs.Click += async (_, _) => await WithSelectedAsync(ManageRefsAsync);

        var stash = Single(new ToolStripMenuItem("Stash (cambios guardados)…"));
        stash.Click += async (_, _) => await WithSelectedAsync(StashAsync);

        var undo = Single(new ToolStripMenuItem("Deshacer el último commit…"));
        undo.Click += async (_, _) => await WithSelectedAsync(UndoCommitAsync);

        Single(_miCommit).Click += async (_, _) => await WithSelectedAsync(r => CommitAsync(r));
        Single(_miRemote).Click += async (_, _) => await WithSelectedAsync(AssignRemoteAsync);
        _miPush.Click += async (_, _) => await PushAsync(SelectedAll());
        _miStash.Click += async (_, _) => await WithSelectedAsync(StashAndPullAsync);
        _miMerge.Click += async (_, _) => await WithSelectedAsync(MergeAsync);
        _miBranch.Click += async (_, _) => await WithSelectedAsync(ChooseBranchAsync);
        Single(_miLogin).Click += async (_, _) => await WithSelectedAsync(LoginAsync);
        _miLoginNow.Click += async (_, _) => await WithSelectedAsync(LoginAsync);
        var resolve = new ToolStripMenuItem("Resolver");
        resolve.DropDownItems.AddRange(new ToolStripItem[] { _miStash, _miMerge, _miBranch, _miLoginNow });

        // Estas dos valen también para varios repositorios seleccionados.
        var update = new ToolStripMenuItem("Actualizar (pull)");
        update.Click += async (_, _) => await OnSelectedAsync("Actualizar", _c.RecheckAsync);
        var check = new ToolStripMenuItem("Comprobar este repositorio");
        check.Click += async (_, _) => await OnSelectedAsync("Comprobar", _c.CheckRepoAsync);
        var exclude = Single(new ToolStripMenuItem("Excluir este repositorio…"));
        exclude.Click += (_, _) => WithSelected(ExcludeRepo);

        var openMenu = new ToolStripMenuItem("Abrir");
        var copyMenu = new ToolStripMenuItem("Copiar");
        copyMenu.DropDownItems.AddRange(new ToolStripItem[] { copyPath, _miCopyCmd });
        var more = new ToolStripMenuItem("Más");
        more.DropDownItems.AddRange(new ToolStripItem[] { undo, _miRemote, _miLogin, exclude });
        var quickEnd = new ToolStripSeparator();

        // De lo más usado a lo menos: actuar sobre el repositorio, consultar y, al final, abrir, copiar y lo delicado.
        _menu.Items.AddRange(new ToolStripItem[]
        {
            quickEnd, check, update, _miPush, _miCommit, explore, resolve, new ToolStripSeparator(), browse, refs, stash, new ToolStripSeparator(),
            openMenu, copyMenu, new ToolStripSeparator(), more,
        });
        void Refresh(List<RepoResult> rows)
        {
            var one = rows.Count == 1 ? rows[0] : null;
            var idle = !_c.IsRunning;

            foreach (var item in _singleOnly) item.Enabled = one is not null && idle;
            _miCopyCmd.Enabled = one is not null && one.SuggestedCommand.Length > 0;
            openMenu.Enabled = copyMenu.Enabled = one is not null;
            more.Enabled = one is not null && idle;
            check.Enabled = update.Enabled = rows.Count > 0 && idle;
            check.Text = rows.Count > 1 ? $"Comprobar los {rows.Count} seleccionados" : "Comprobar este repositorio";
            update.Text = rows.Count > 1 ? $"Actualizar los {rows.Count} seleccionados (pull)" : "Actualizar (pull)";
            browse.Enabled = one is not null; // solo consulta: se puede usar aunque haya una ejecución en marcha
            open.Enabled = term.Enabled = code.Enabled = copyPath.Enabled = one is not null; // estas no tocan git

            var pushable = rows.Count(r => r.CanPush);
            _miPush.Available = pushable > 0;
            _miPush.Enabled = pushable > 0 && idle;
            _miPush.Text = rows.Count > 1 ? $"Subir los {pushable} que tienen commits pendientes…" : "Subir (push)…";
            _miStash.Available = one?.HasLocalChanges == true;
            _miMerge.Available = one?.CanMerge == true;
            _miBranch.Available = one?.RemoteBranchGone == true;
            _miLoginNow.Available = one?.AuthFailed == true;
            resolve.Available = one is { HasLocalChanges: true } or { CanMerge: true } or { RemoteBranchGone: true } or { AuthFailed: true };
            resolve.Enabled = idle;
        }
        _grid.ContextMenuStrip = _menu;

        // El doble clic hace lo mismo que la opción del menú elegida en Ajustes.
        var actions = new Dictionary<string, ToolStripItem>
        {
            [DoubleClickActions.Folder] = open, [DoubleClickActions.Terminal] = term, [DoubleClickActions.VsCode] = code,
            [DoubleClickActions.Web] = web, [DoubleClickActions.History] = browse, [DoubleClickActions.Refs] = refs,
            [DoubleClickActions.Commit] = _miCommit, [DoubleClickActions.Stash] = stash,
            [DoubleClickActions.Check] = check, [DoubleClickActions.Update] = update,
        };
        // La acción del doble clic va en negrita; si es de «Abrir», además sube arriba del todo.
        var bold = new Font(_menu.Font, FontStyle.Bold);
        void Arrange()
        {
            var chosen = actions.GetValueOrDefault(_c.Settings.DoubleClick) ?? open;
            var quick = new ToolStripItem[] { open, term, code, web };
            openMenu.DropDownItems.Clear();
            openMenu.DropDownItems.AddRange(quick.Where(i => i != chosen).ToArray());
            if (quick.Contains(chosen)) _menu.Items.Insert(0, chosen);
            quickEnd.Available = quick.Contains(chosen);
            foreach (var item in actions.Values) item.Font = item == chosen ? bold : _menu.Font;
        }
        Arrange();
        _menu.Opening += (_, e) =>
        {
            var rows = SelectedAll();
            var at = _grid.PointToClient(Cursor.Position);
            if (_grid.HitTest(at.X, at.Y).Type == DataGridViewHitTestType.ColumnHeader) e.Cancel = true; // la cabecera tiene el suyo
            else if (rows.Count == 0) e.Cancel = true;
            else { Arrange(); Refresh(rows); }
        };

        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || _grid.Rows[e.RowIndex].Tag is not RepoResult clicked) return;
            Refresh(new List<RepoResult> { clicked });
            var item = actions.GetValueOrDefault(_c.Settings.DoubleClick) ?? open;
            if (item.Enabled) item.PerformClick();
            else _status.Text = "Hay una ejecución en marcha: el doble clic estará disponible cuando termine.";
        };
    }

    private void BuildHistory()
    {
        _history.Columns.Add("Fecha", 130);
        _history.Columns.Add("Origen", 90);
        _history.Columns.Add("Revisados", 70, HorizontalAlignment.Right);
        _history.Columns.Add("Actualiz.", 65, HorizontalAlignment.Right);
        _history.Columns.Add("Problemas", 70, HorizontalAlignment.Right);
        _historyDetail.Font = new Font("Consolas", 9f);
    }

    private void WireEvents()
    {
        _run.Click += async (_, _) => await UpdateAndOfferPushAsync();
        _check.Click += async (_, _) => await _c.RunAsync("comprobación", RunMode.Check);
        _pushAll.Click += async (_, _) => await PushAsync(_c.Results);
        _newRepo.Click += async (_, _) => await NewRepoAsync();
        _clone.Click += async (_, _) => await CloneAsync("");
        _news.Click += (_, _) =>
        {
            if (_c.Git is not { } git) return;
            new NewsForm(new NewsReader(git), _c.Results.Select(r => r.Path).ToList()).Show();
        };
        _help.Click += (_, _) => OpenHelp();
        _logs.Click += (_, _) => { using var dlg = new LogsForm(); dlg.ShowDialog(this); };
        _updates.Click += (_, _) => OpenUpdates();
#if FULL
        var compare = new ToolStripMenuItem("Comparar archivos o carpetas…");
        compare.Click += (_, _) => OpenCompare();
        ((ToolStripMenuItem)_settings.OwnerItem!).DropDownItems.Insert(0, compare);
        var files = new ToolStripMenuItem("Explorador de archivos…");
        files.Click += (_, _) => OpenExplorer();
        ((ToolStripMenuItem)_settings.OwnerItem!).DropDownItems.Insert(0, files);
        var self = new ToolStripMenuItem("Buscar actualizaciones de GitUpdater…");
        self.Click += (_, _) => OpenAppUpdate();
        var menu = (ToolStripMenuItem)_updates.OwnerItem!;
        menu.DropDownItems.Insert(menu.DropDownItems.IndexOf(_updates) + 1, self);
#endif
        _about.Click += (_, _) => OpenHelp(HelpForm.InfoTab);
        _explore.Click += async (_, _) => await ExploreAsync();
        _consoleToggle.CheckedChanged += (_, _) => SetConsoleVisible(_consoleToggle.Checked);
        _console.HideRequested += (_, _) => _consoleToggle.Checked = false;
        _console.DetailChanged += (_, _) => _c.SaveConsolePrefs(_consoleToggle.Checked, _console.ShowDetail);
        _cancel.Click += (_, _) => { _c.Cancel(); _actionCts?.Cancel(); };
        _settings.Click += (_, _) => OpenSettings();
        // La casilla de la lista y la opción del menú son el mismo filtro.
        _onlyAttention.CheckedChanged += (_, _) => { _miOnlyAttention.Checked = _onlyAttention.Checked; ReloadGrid(); };
        _miOnlyAttention.CheckedChanged += (_, _) => _onlyAttention.Checked = _miOnlyAttention.Checked;
        _miShowPath.CheckedChanged += (_, _) =>
        {
            _grid.Columns["Repo"]!.Visible = _miShowPath.Checked;
            _c.SaveShowPath(_miShowPath.Checked);
            ReloadGrid();
        };
        _search.TextChanged += (_, _) => ReloadGrid();
        _search.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { _search.Clear(); e.SuppressKeyPress = true; } };

        _grid.SelectionChanged += (_, _) => ShowDetail();
        _changes.LinkClicked += async (_, _) =>
        {
            if (_c.IsRunning) { _status.Text = "Hay una ejecución en marcha: podrás ver los cambios cuando termine."; return; }
            await WithSelectedAsync(r => CommitAsync(r, "Cambios sin guardar"));
        };
        _grid.CellMouseDown += (_, e) =>
        {
            // Con el botón derecho se selecciona la fila bajo el ratón, salvo que ya forme parte de la selección.
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && !_grid.Rows[e.RowIndex].Selected)
            {
                _grid.ClearSelection();
                _grid.Rows[e.RowIndex].Selected = true;
            }
        };
        _grid.CellMouseEnter += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || _grid.Columns[e.ColumnIndex].Name is not (NameColumn or "Repo" or "Rama")) return;
            // En estas columnas manda el cuadro propio, que también enseña la ruta entera.
            _grid.ShowCellToolTips = false;
            _hovered = _grid.Rows[e.RowIndex].Tag as RepoResult;
            _peekDelay.Start();
        };
        _grid.CellMouseLeave += (_, _) => HidePeek();
        _grid.CellMouseDown += (_, _) => HidePeek();
        _grid.Scroll += (_, _) => HidePeek();
        _peekDelay.Tick += (_, _) =>
        {
            _peekDelay.Stop();
            if (_hovered is not { } over) return;
            _peeking = true;
            LoadRemotes(over.Path);
            ShowPeek();
        };
        Disposed += (_, _) => { _peekDelay.Dispose(); _peek.Dispose(); };
        // Sin doble búfer, repintar la columna varias veces por segundo parpadea.
        typeof(DataGridView).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(_grid, true);
        _grid.CellPainting += PaintActivity;
        _activityTick.Tick += (_, _) =>
        {
            var active = RepoActivity.Any;
            if (!active && !_wasActive) return;
            _wasActive = active;
            _activityPhase = (_activityPhase + 25) % 1000;
            _grid.InvalidateColumn(_grid.Columns["Estado"]!.Index);
        };
        _activityTick.Start();
        Disposed += (_, _) => _activityTick.Dispose();
        // Al agrandar la consola se respeta el detalle y queda sitio para algunas filas.
        _consoleSplitter.MouseDown += (_, _) => _consoleSplitter.MinExtra = _detailPanel.Height + 150;
        Menus.Attach(_history, menu => { if (_history.SelectedItems.Count > 0) menu.Copy("Copiar el detalle", _historyDetail.Text); });
        _history.SelectedIndexChanged += (_, _) => ShowHistoryDetail();
        if (_c.Git is { } runner)
            CommitLinks.Attach(_commits, runner, i => new CommitRef(_commitsOf, i.Text), async () => await RefreshRowAsync(_commitsOf));

        _c.RunStarted += (_, _) =>
        {
            _bar.Value = 0;
            _bar.Visible = true;
            SetRunningState(true);
            _status.Text = "Buscando repositorios…";
        };
        _c.ProgressChanged += (_, p) =>
        {
            _bar.Maximum = Math.Max(1, p.Total);
            _bar.Value = Math.Min(p.Done, _bar.Maximum);
            if (p.Last is not null) ShowResult(p.Last);
            _status.Text = $"Trabajando… {p.Done} de {p.Total}";
        };
        _c.RunFinished += (_, _) => { FinishRun(); ReloadHistory(); };
        _c.RunCancelled += (_, _) => { FinishRun(); _status.Text = "Cancelado. Los resultados son parciales."; };
        _c.Failed += (_, msg) =>
        {
            FinishRun();
            MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
        _c.GitMissing += async (_, _) =>
        {
            if (Visible) await GitSetup.OfferInstallAsync(this, _c);
        };
        _c.ResultsChanged += (_, _) => { ForgetRemotes(); ReloadGrid(); };
    }

    // ── Estado y datos ───────────────────────────────────────────────────────────

    private void SetConsoleVisible(bool visible)
    {
        _console.Visible = _consoleSplitter.Visible = visible;
        _c.SaveConsolePrefs(visible, _console.ShowDetail);
    }

    // Ctrl+Ñ (o Ctrl+` en teclado inglés) muestra u oculta la consola.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F1) { OpenHelp(); return true; }
        if (keyData == (Keys.Control | Keys.F)) { _tabs.SelectedIndex = 0; _search.Focus(); _search.SelectAll(); return true; }
        if (keyData == (Keys.Control | Keys.Oem3)) { _consoleToggle.Checked = !_consoleToggle.Checked; return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void SetRunningState(bool running)
    {
        _run.Enabled = _check.Enabled = _pushAll.Enabled = _newRepo.Enabled = _clone.Enabled = _settings.Enabled = !running;
        _cancel.Enabled = running;
    }

    private void FinishRun()
    {
        _bar.Visible = false;
        SetRunningState(false);
        ForgetRemotes();
        ReloadGrid();
        UpdateStatusText();
    }

    private void UpdateStatusText()
    {
        var rec = _c.LastRecord;
        if (_c.LastRunTime is not { } time || rec is null)
        {
            _status.Text = "Todavía no se ha ejecutado. Pulsa «Actualizar ahora» o «Comprobar».";
            return;
        }
        // Los que están por subir no se cuentan como «al día».
        var toPush = rec.Items.Count(r => r.CanPush);
        var current = rec.UpToDate - rec.Items.Count(r => r.CanPush && r.Status == RepoStatus.UpToDate);
        _status.Text = $"Última ejecución: {time:dd/MM/yyyy HH:mm} — {rec.Total} repositorios, {rec.Updated} actualizados, " +
                       $"{current} al día" + (toPush > 0 ? $", {toPush} por subir" : "") + (rec.Behind > 0 ? $", {rec.Behind} por bajar" : "") +
                       $", {rec.Skipped} omitidos, {rec.Problems} con problemas";
    }

    private bool Passes(RepoResult r) => RepoFilter.Matches(r, _search.Text) && Attention(r);

    private bool Attention(RepoResult r) => !_onlyAttention.Checked || r.NeedsAttention || r.HasPending || r.Status == RepoStatus.Behind || r.CanPush;

    private void ReloadGrid()
    {
        HidePeek();
        var selected = SelectedAll().Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _grid.Rows.Clear();
        var pending = _c.Results.Count(r => r.CanPush);
        _pushAll.Text = pending > 0 ? $"Subir pendientes ({pending})…" : "Subir pendientes…";
        _names = RepoNames.Of(_c.Results.Select(r => r.Path));
        Shell.KnowRepos(_c.Results.Select(r => r.Path));
        // Sin la ruta a la vista, el orden que se entiende es el de los nombres.
        foreach (var r in _c.Results.Where(Passes).OrderBy(r => _miShowPath.Checked ? r.Path : _names[r.Path], StringComparer.OrdinalIgnoreCase)) AddRow(r);

        foreach (DataGridViewRow row in _grid.Rows)
            row.Selected = selected.Contains(((RepoResult)row.Tag!).Path);
        if (_grid.Rows.Count > 0 && _grid.SelectedRows.Count == 0) _grid.Rows[0].Selected = true;
        ShowDetail();
    }

    private void AddRow(RepoResult r) => SetRow(_grid.Rows[_grid.Rows.Add()], r);

    /// <summary>Un repositorio recién revisado: su fila se actualiza donde está, sin vaciar la lista.</summary>
    private void ShowResult(RepoResult r)
    {
        var row = _grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(x => x.Tag is RepoResult old && old.Path.Equals(r.Path, StringComparison.OrdinalIgnoreCase));
        if (row is not null) SetRow(row, r);
        else if (Passes(r)) AddRow(r);
    }

    private void SetRow(DataGridViewRow row, RepoResult r)
    {
        var firstLine = r.Detail.Split('\n')[0].Trim();
        row.SetValues(
            r.ListLabel, Shell.Shorten(r.Path), r.Remotes.Count > 1 ? $"{r.Branch} · {string.Join(" + ", r.Remotes.Select(x => RemoteUrl.Server(x.Url)))}" : r.Branch,
            r.Ahead > 0 ? "↑ " + r.Ahead : "", r.Behind > 0 ? "↓ " + r.Behind : "",
            r.PulledAt?.ToString(DateFormat) ?? "", firstLine, string.Join(" · ", r.Notes),
            r.PushedAt?.ToString(DateFormat) ?? "", // añadida al final; en pantalla va junto a «Último pull»
            _names.GetValueOrDefault(r.Path) ?? RepoNames.Of(new[] { r.Path })[r.Path], // durante una ejecución aún no está
            string.Join(" + ", r.Servers.Values.Distinct()),
            r.ChangedFiles.Count > 0 ? r.ChangedFiles.Count.ToString() : "",
            r.OtherUnpushed.Count > 0 ? r.OtherUnpushed.Sum(x => x.Count).ToString() : "",
            Path.GetFileName(Path.GetDirectoryName(r.Path.TrimEnd('\\', '/'))) ?? "",
            r.LastCommitAt is { } last ? last.ToString(DateFormat) + "  " + r.LastCommitSubject : "",
            r.LastTag);
        row.Tag = r;
        row.Cells[NameColumn].Style.Font = _nameFont ??= new Font(_grid.Font, FontStyle.Bold);
        if (_c.Settings.ColorRows)
        {
            var color = ColorTranslator.FromHtml(RowColors.Of(_c.Settings.ColorsOf(Theming.Current.Key), RowColors.KeyFor(r), Theming.Current));
            row.DefaultCellStyle.BackColor = color;
            // En los temas, el texto conserva el color del tema (salvo que el fondo elegido no lo deje leer).
            row.DefaultCellStyle.ForeColor = Theming.RowText(color);
        }
        var plain = Theming.Current.Key == Themes.Light;
        row.DefaultCellStyle.SelectionBackColor = plain ? SystemColors.Highlight : Theming.Of(Theming.Current.Selection);
        row.DefaultCellStyle.SelectionForeColor = plain ? SystemColors.HighlightText : Theming.Of(Theming.Current.SelectionText);
    }

    private void PaintActivity(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || _grid.Columns[e.ColumnIndex].Name != "Estado"
            || _grid.Rows[e.RowIndex].Tag is not RepoResult r || RepoActivity.Get(r.Path) is not { } activity
            || e.Graphics is not { } g || e.CellStyle is not { } style) return;

        e.Paint(e.CellBounds, DataGridViewPaintParts.All & ~DataGridViewPaintParts.ContentForeground);
        var selected = e.State.HasFlag(DataGridViewElementStates.Selected);
        var area = Rectangle.Inflate(e.CellBounds, -3, -3);
        if (!activity.Waiting && area.Width > 0)
        {
            var color = selected ? style.SelectionForeColor : Theming.Current.Key == Themes.Light ? SystemColors.Highlight : Theming.Of(Theming.Current.Link);
            using var fill = new SolidBrush(Color.FromArgb(selected ? 70 : 100, color));
            if (activity.Percent is { } percent) g.FillRectangle(fill, area.X, area.Y, area.Width * percent / 100, area.Height);
            else
            {
                // Sin porcentaje, un bloque que va pasando.
                var width = Math.Max(16, area.Width / 3);
                var x = area.X + (area.Width + width) * _activityPhase / 1000 - width;
                g.FillRectangle(fill, Rectangle.Intersect(area, new Rectangle(x, area.Y, width, area.Height)));
            }
        }
        TextRenderer.DrawText(g, activity.Text, style.Font ?? _grid.Font, Rectangle.Inflate(e.CellBounds, -4, 0),
            selected ? style.SelectionForeColor : style.ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        e.Handled = true;
    }

    /// <summary>Los resultados de todas las filas seleccionadas.</summary>
    private List<RepoResult> SelectedAll() =>
        _grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index).Select(r => r.Tag).OfType<RepoResult>().ToList();

    /// <summary>El resultado de la fila seleccionada (si hay varias, la primera).</summary>
    private RepoResult? Selected() => SelectedAll().FirstOrDefault();

    private void ShowDetail()
    {
        var all = SelectedAll();
        if (all.Count == 1) LoadRemotes(all[0].Path);
        ShowCommits(all.Count == 1 ? all[0] : null);
        _changes.Visible = all.Count == 1 && all[0].ChangedFiles.Count > 0;
        if (_changes.Visible) _changes.Text = $"⚠ Ver los cambios sin guardar ({all[0].ChangedFiles.Count})";
        ShowDetailText();
    }

    private void ShowDetailText()
    {
        var all = SelectedAll();
        if (all.Count == 0) { _detail.Clear(); return; }
        if (all.Count > 1)
        {
            _detail.Text = $"{all.Count} repositorios seleccionados · {all.Count(r => r.CanPush)} con commits pendientes de subir.";
            return;
        }

        var r = all[0];
        var lines = new List<string> { r.Path, $"Estado: {r.StateLabel}" + (r.Branch.Length > 0 ? $"   Rama: {r.Branch}" : "") };
        if (r.Ahead > 0 || r.Behind > 0) lines.Add($"Por subir: {r.Ahead}   Por bajar: {r.Behind}");
        if (r.PulledAt is { } pulled) lines.Add($"Último pull con cambios: {pulled.ToString(DateFormat)}");
        if (r.PushedAt is { } sent) lines.Add($"Último push: {sent.ToString(DateFormat)}");
        var info = _remoteInfo.GetValueOrDefault(r.Path);
        if (r.Remotes.Count < 2)
        {
            if (info is { Count: > 0 }) lines.AddRange(info.Select(x => $"Remoto: {Describe(x)}"));
            else if (r.Servers.Count > 0) lines.Add("Remoto: " + string.Join(", ", r.Servers.Keys.Select(r.RemoteLabel)));
        }
        if (r.Remotes.Count > 1)
        {
            lines.Add("");
            lines.Add("Remotos:");
            string Where(RemoteState x) => info?.FirstOrDefault(i => i.Name == x.Name) is { } known ? $"{x.Name}: {Describe(known)}" : $"{x.Name} en {RemoteUrl.Server(x.Url)}";
            lines.AddRange(r.Remotes.Select(x => $"    {Where(x)}{(x.Primary ? " (se baja de él)" : "")}: {x.Summary}   {ActivityLog.Redact(x.Url)}"));
        }
        if (r.Detail.Length > 0) { lines.Add(""); lines.Add(r.Detail); }
        if (r.Notes.Any()) { lines.Add(""); lines.AddRange(r.Notes.Select(w => "⚠ " + w)); }
        if (r.ChangedFiles.Count > 0) lines.AddRange(r.ChangedFiles.Take(50).Select(f => "    " + f));
        if (r.ChangedFiles.Count > 50) lines.Add($"    … y {r.ChangedFiles.Count - 50} más");
        if (r.Status.IsProblem() || r.Status == RepoStatus.Skipped) { lines.Add(""); lines.Add("Comando sugerido:  " + r.SuggestedCommand); }
        var text = string.Join(Environment.NewLine, lines.SelectMany(l => l.Split('\n')).Select(l => l.TrimEnd('\r')));
        if (_detail.Text != text) _detail.Text = text; // si no, al llegar la visibilidad saltaría el desplazamiento
    }

    private string Describe(RemoteInfo remote) => RepoInfo.Describe(remote, _seen.GetValueOrDefault(remote.Url));

    /// <summary>Lo que enseña el cuadro flotante de un repositorio.</summary>
    public string PeekText(RepoResult r)
    {
        var lines = new List<string>();
        if (_remoteInfo.GetValueOrDefault(r.Path) is not { } info) lines.Add("comprobando…");
        else if (info.Count == 0) lines.Add("Sin remoto: solo está en tu PC");
        else lines.AddRange(info.Select(x => (info.Count > 1 ? x.Name + ": " : "") + Describe(x)));
        lines.Add(r.Path);
        return string.Join(Environment.NewLine, lines);
    }

    private void ShowPeek()
    {
        if (!_peeking || _hovered is not { } r) return;
        var at = _grid.PointToClient(Cursor.Position);
        _peek.Show(PeekText(r), _grid, at.X + 16, at.Y + 20, 20000);
    }

    private void HidePeek()
    {
        _peekDelay.Stop();
        if (_peeking) _peek.Hide(_grid);
        _peeking = false;
        _hovered = null;
        _grid.ShowCellToolTips = true;
    }

    /// <summary>Los remotos pueden haber cambiado; las respuestas «sin determinar» se vuelven a preguntar.</summary>
    private void ForgetRemotes()
    {
        _remoteInfo.Clear();
        foreach (var url in _seen.Where(s => s.Value == Visibility.Unknown).Select(s => s.Key).ToList()) _seen.Remove(url);
    }

    private async void LoadRemotes(string path)
    {
        if (_remoteInfo.ContainsKey(path) || _c.Git is not { } git || !Directory.Exists(path)) return;
        _remoteInfo[path] = null;
        void Refresh()
        {
            ShowDetailText();
            ShowPeek();
        }
        try
        {
            var remotes = await RepoInfo.RemotesAsync(git, path);
            if (IsDisposed) return;
            _remoteInfo[path] = remotes;
            Refresh();
            foreach (var remote in remotes)
            {
                if (_seen.ContainsKey(remote.Url)) continue;
                _seen[remote.Url] = null;
                _seen[remote.Url] = await RepoInfo.VisibilityAsync(git, remote.Url);
                if (IsDisposed) return;
                Refresh();
            }
        }
        catch (Exception ex) { ActivityLog.Warning("información", ex.Message); }
    }

    /// <summary>Los últimos commits del repositorio elegido, marcando los que faltan por subir y los recién bajados.</summary>
    private async void ShowCommits(RepoResult? r)
    {
        var path = _commitsOf = r?.Path ?? "";
        _commits.Items.Clear();
        _detailSplit.Panel2Collapsed = true;
        if (r is null || _c.Git is not { } git || !Directory.Exists(path)) return;

        var log = await git.RunAsync(path, new[] { "log", "-n", "30", "--format=%h%x1f%cd%x1f%s", "--date=format:%d/%m/%Y %H:%M" }, silent: true);
        var unpushed = await git.RunAsync(path, new[] { "log", "-n", "30", "--format=%h", "@{upstream}..HEAD" }, silent: true);
        // Mientras tanto se puede haber elegido otra fila o cerrado la ventana.
        if (IsDisposed || path != _commitsOf || !log.Ok || _commits.Items.Count > 0) return;

        var pending = unpushed.Ok ? unpushed.Lines.ToHashSet() : new HashSet<string>();
        var pulled = r.NewCommits.Select(c => c.Split(' ')[0]).ToHashSet();
        foreach (var f in log.Lines.Select(l => l.Split('\u001f')).Where(f => f.Length == 3))
            _commits.Items.Add(new ListViewItem(new[] { f[0], f[1], f[2], pending.Contains(f[0]) ? "↑ por subir" : pulled.Contains(f[0]) ? "↓ nuevo" : "" }));
        _detailSplit.Panel2Collapsed = _commits.Items.Count == 0;
    }

    private void ReloadHistory()
    {
        _runs = HistoryStore.Load();
        _history.Items.Clear();
        foreach (var run in _runs)
        {
            var item = new ListViewItem(run.End.ToString("dd/MM/yyyy HH:mm"));
            item.SubItems.AddRange(new[] { run.Trigger, run.Total.ToString(), run.Updated.ToString(), run.Problems.ToString() });
            if (run.Problems > 0) item.ForeColor = Theming.Of(Theming.Current.Error);
            _history.Items.Add(item);
        }
        if (_history.Items.Count > 0) _history.Items[0].Selected = true;
    }

    private void ShowHistoryDetail()
    {
        if (_history.SelectedIndices.Count == 0) { _historyDetail.Clear(); return; }
        var run = _runs[_history.SelectedIndices[0]];
        var lines = new List<string>
        {
            $"{run.End:dd/MM/yyyy HH:mm:ss}  ({(run.End - run.Start).TotalSeconds:0} s, {run.Trigger})",
            $"{run.Total} revisados · {run.Updated} actualizados · {run.UpToDate} al día" +
                (run.Behind > 0 ? $" · {run.Behind} por bajar" : "") + $" · {run.Skipped} omitidos · {run.Problems} con problemas",
            "",
        };
        foreach (var r in run.Items)
        {
            lines.Add($"[{r.StateLabel}] {r.Path}");
            foreach (var l in r.Detail.Split('\n', StringSplitOptions.RemoveEmptyEntries)) lines.Add("    " + l.TrimEnd('\r'));
            foreach (var w in r.Warnings) lines.Add("    ⚠ " + w);
        }
        if (run.Items.Count == 0) lines.Add("Todo estaba al día.");
        _historyDetail.Text = string.Join(Environment.NewLine, lines);
    }

    // ── Acciones ─────────────────────────────────────────────────────────────────

    /// <summary>Comprueba o actualiza los repositorios seleccionados, de uno en uno y con un solo «Cancelar».</summary>
    private async Task OnSelectedAsync(string verb, Func<string, CancellationToken, Task<RepoResult?>> work)
    {
        var paths = SelectedAll().Select(r => r.Path).ToList();
        if (paths.Count == 0) return;
        var title = paths.Count == 1 ? $"{verb} {Shell.Name(paths[0])}" : $"{verb} {paths.Count} repositorios";
        await RunActionAsync(title, async ct =>
        {
            var lines = new List<string>();
            var problems = 0;
            foreach (var path in paths)
            {
                ct.ThrowIfCancellationRequested();
                var fresh = await work(path, ct);
                if (fresh is null) return new ActionOutcome(false, "No se encuentra git.");
                if (fresh.Status.IsProblem()) problems++;
                var line = $"{fresh.Status.Label()}. {fresh.Detail}".Trim();
                lines.Add(paths.Count == 1 ? line : $"{Shell.Name(path)}: {line}");
            }
            if (paths.Count > 1) lines.Insert(0, $"{paths.Count} revisados, {problems} con problemas.");
            return new ActionOutcome(problems == 0, string.Join("\n", lines));
        });
    }

    private void WithSelected(Action<RepoResult> action)
    {
        if (Selected() is { } r) action(r);
    }

    private async Task WithSelectedAsync(Func<RepoResult, Task> action)
    {
        if (Selected() is { } r) await action(r);
    }

    private async Task OpenWebAsync(RepoResult r)
    {
        var url = await _c.WebUrlAsync(r.Path);
        if (url is null)
        {
            MessageBox.Show(this, "El remoto de este repositorio no es un servidor web (GitHub, GitLab…), así que no hay página que abrir.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private async Task StashAndPullAsync(RepoResult r)
    {
        var ok = MessageBox.Show(this,
            $"Se van a guardar temporalmente tus cambios locales (también los archivos nuevos) de:\n\n{r.Path}\n\n" +
            "Después se hará el pull y se volverán a aplicar tus cambios.\n" +
            "Si al devolverlos hay conflictos, quedarán guardados en el stash (git stash list).\n\n" +
            (r.Detail.Length > 0 ? "Motivo del bloqueo:\n" + r.Detail + "\n\n" : "") + "¿Continuar?",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
        if (!ok) return;
        await RunActionAsync($"Guardar cambios, pull y devolverlos ({Shell.Name(r.Path)})", ct => _c.StashAndPullAsync(r.Path, ct));
    }

    private async Task MergeAsync(RepoResult r)
    {
        var ok = MessageBox.Show(this,
            $"Se fusionarán los commits remotos con los locales de:\n\n{r.Path}\n\n" +
            "Se creará un commit de fusión. Antes se ha comprobado que no hay conflictos.\n\n¿Continuar?",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
        if (!ok) return;
        await RunActionAsync($"Fusionar con el remoto ({Shell.Name(r.Path)})", ct => _c.MergeAsync(r.Path, ct));
    }

    private async Task ChooseBranchAsync(RepoResult r)
    {
        var ctBranches = BeginBusy("Consultando las ramas del servidor");
        (ActionOutcome Outcome, List<string> Branches) prune;
        try { prune = await _c.PruneAndListBranchesAsync(r.Path, ctBranches); }
        catch (OperationCanceledException) { _status.Text = "Consulta cancelada."; return; }
        finally { EndBusy(); }
        if (!prune.Outcome.Ok)
        {
            MessageBox.Show(this, "No se pudo consultar el servidor:\n" + prune.Outcome.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new BranchDialog(r.Path, r.Branch, prune.Branches);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var chosen = dlg.Unset ? null : dlg.Chosen;
        await RunActionAsync($"Cambiar la rama remota ({Shell.Name(r.Path)})", ct => _c.SetUpstreamAsync(r.Path, chosen, ct));
    }

    private async Task LoginAsync(RepoResult r)
    {
        var ok = MessageBox.Show(this,
            $"Se va a probar el acceso al servidor de:\n\n{r.Path}\n\n" +
            "También se comprueba que puedas subir, sin subir nada. Si hacen falta credenciales, git abrirá su ventana de inicio de sesión (o el navegador). " +
            "Al terminar quedarán guardadas y las actualizaciones automáticas funcionarán sin preguntar.\n\n¿Continuar?",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
        if (!ok) return;
        await RunActionAsync($"Probar el acceso ({Shell.Name(r.Path)})", ct => _c.LoginAsync(r.Path, ct));
    }

    /// <summary>Sube los repositorios que el usuario elija entre los que tienen commits pendientes.</summary>
    private async Task PushAsync(IReadOnlyList<RepoResult> candidates)
    {
        var pushable = candidates.Where(r => r.CanPush).ToList();
        if (pushable.Count == 0)
        {
            MessageBox.Show(this, "No hay commits pendientes de subir. Pulsa «Comprobar» para consultar el servidor.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        PushItem[] items;
        BeginBusy("Leyendo los commits pendientes");
        try
        {
            items = await Task.WhenAll(pushable.Select(async r => new PushItem(r,
                // Si al principal no le falta nada, se enseña lo que le falta al otro.
                r.Ahead == 0 && r.OtherPending.FirstOrDefault() is { } other && _c.Git is { } git
                    ? await Remotes.CommitsForAsync(git, r.Path, other.Name, r.Branch)
                    : await _c.UnpushedAsync(r.Path))));
        }
        finally { EndBusy(); }

        using var dlg = new PushDialog(items, _c.Git);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        _c.SavePushRemotes(dlg.Choices);
        var chosen = dlg.Selected;
        var done = new List<string>();
        var failed = new List<string>();
        var cancelled = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var ct = BeginBusy($"Subiendo {chosen.Count} repositorio(s)");
        try
        {
            for (var i = 0; i < chosen.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(chosen[i].Path.TrimEnd('\\', '/'));
                _status.Text = $"Subiendo {i + 1} de {chosen.Count}… {Shell.Name(chosen[i].Path)}";
                var outcome = dlg.RemotesFor(chosen[i]) is { } remotes
                    ? await _c.PushToAsync(chosen[i].Path, remotes, ct)
                    : await _c.PushAsync(chosen[i].Path, ct);
                if (outcome.Ok) ActivityLog.Success(name, "✓ " + outcome.Message);
                else ActivityLog.Error(name, "✗ " + outcome.Message);
                (outcome.Ok ? done : failed).Add(outcome.Ok
                    ? Shell.Name(chosen[i].Path)
                    : $"{Shell.Name(chosen[i].Path)}\n    {outcome.Message.Replace("\n", "\n    ")}");
            }
        }
        catch (OperationCanceledException) { cancelled = true; }
        finally { EndBusy(); }

        if (failed.Count == 0)
        {
            var msg = cancelled ? $"Subida cancelada: {done.Count} subidos antes de parar." : $"✓ Subidos {done.Count} repositorio(s).";
            _status.Text = msg;
            if (cancelled) ActivityLog.Warning("acción", "⊘ " + msg);
            else
            {
                ActivityLog.Success("acción", msg);
                NotifyIfAway("Subir commits", true, msg, clock);
            }
            return;
        }

        NotifyIfAway("Subir commits", false, $"No se pudieron subir {failed.Count}.", clock);
        var text = $"Subidos correctamente: {done.Count}";
        if (done.Count > 0) text += "\n  " + string.Join("\n  ", done);
        text += $"\n\nNo se pudieron subir: {failed.Count}\n  " + string.Join("\n  ", failed);
        _status.Text = $"Subida terminada con {failed.Count} fallo(s).";
        MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private HelpForm? _helpForm;

    public void OpenUpdates(IReadOnlyList<ProductVersion>? known = null)
    {
        using var dlg = new UpdatesForm(_c, known);
        dlg.ShowDialog(this);
    }

#if FULL
    public void OpenAppUpdate(AppRelease? known = null)
    {
        using var dlg = new AppUpdateForm(_c, known);
        dlg.ShowDialog(this);
    }
#endif

    private void OpenWorkspace(string path)
    {
#if FULL
        try { WorkspaceForm.Show(_c, path); }
        catch (Exception ex) { MessageBox.Show(this, "No se pudo abrir el explorador:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
#endif
    }

#if FULL
    /// <summary>El explorador del repositorio señalado en la lista; sin ninguno, del que se elija.</summary>
    private void OpenExplorer()
    {
        if (Selected() is { } r) { OpenWorkspace(r.Path); return; }
        using var pick = new FolderBrowserDialog { Description = "Elige la carpeta de un repositorio", UseDescriptionForTitle = true };
        if (pick.ShowDialog(this) != DialogResult.OK) return;
        var git = Path.Combine(pick.SelectedPath, ".git");
        if (Directory.Exists(git) || File.Exists(git)) OpenWorkspace(pick.SelectedPath);
        else MessageBox.Show(this, "Esa carpeta no es un repositorio de git.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OpenCompare()
    {
        using var pick = new CompareOpenDialog();
        if (pick.ShowDialog(this) != DialogResult.OK || _c.Git is not { } git) return;
        Form view = pick.Folders ? new CompareFoldersForm(git, pick.LeftPath, pick.RightPath) : new CompareFilesForm(git, pick.LeftPath, pick.RightPath);
        view.Show(); // no bloquea la ventana principal
    }
#endif

    /// <summary>Botón «Reintentar» de un aviso: vuelve a actualizar los que tienen problemas.</summary>
    public async Task RetryFailedAsync()
    {
        foreach (var path in _c.Results.Where(r => r.Status.IsProblem()).Select(r => r.Path).ToList())
        {
            if (IsBusy || _c.IsRunning) return;
            await RunActionAsync($"Actualizar {Shell.Name(path)}", async ct =>
            {
                var fresh = await _c.RecheckAsync(path, ct);
                return new ActionOutcome(true, fresh is null ? "No se encuentra git." : $"{fresh.Status.Label()}. {fresh.Detail}".Trim());
            });
        }
    }

    /// <summary>Una sola ventana de ayuda, que no bloquea la principal.</summary>
    public void OpenHelp(int tab = 0)
    {
        if (_helpForm is null || _helpForm.IsDisposed) _helpForm = new HelpForm(_c.Git);
        _helpForm.SelectTab(tab);
        _helpForm.Show();
        _helpForm.Activate();
    }

    public async Task ExploreAsync()
    {
        if (!CanFocus) return; // ya hay un cuadro abierto
        if (_c.Git is null && !await GitSetup.OfferInstallAsync(this, _c)) return;

        using var dlg = new ExploreDialog(RepoUrlInClipboard());
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        OpenBrowser(git => RepoBrowser.Remote(git, dlg.Url));
    }

    /// <summary>Abre la ventana de historial y README; no bloquea la principal.</summary>
    private void OpenBrowser(Func<GitRunner, RepoBrowser> create)
    {
        if (_c.Git is not { } git)
        {
            MessageBox.Show(this, "No se encuentra git.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        new BrowseForm(create(git)) { CloneRequested = CloneAsync, Reverted = async path => await RecheckAsync(path) }.Show();
    }

    /// <summary>Vuelve a mirar un repositorio que otra ventana ha cambiado.</summary>
    private async Task RecheckAsync(string repo)
    {
        if (IsDisposed || IsBusy) return;
        await RunActionAsync($"Comprobar ({Shell.Name(repo)})", async ct =>
        {
            await _c.CheckRepoAsync(repo, ct);
            return new ActionOutcome(true, "");
        });
    }

    /// <summary>
    /// «Actualizar ahora»: hace el pull y, si quedan commits sin subir, enseña la lista para subirlos.
    /// Solo aquí: las ejecuciones automáticas y las de la bandeja no abren nada.
    /// </summary>
    private async Task UpdateAndOfferPushAsync()
    {
        var previous = _c.LastRunTime;
        await _c.RunAsync("manual");
        if (_c.LastRunTime == previous) return; // cancelada, fallida o sin git
        if (!Visible || WindowState == FormWindowState.Minimized || !CanFocus || IsBusy) return;
        if (_c.Results.Any(r => r.CanPush)) await PushAsync(_c.Results);
    }

    /// <summary>
    /// «Subir todo lo pendiente» de la bandeja: primero consulta los servidores, para no fiarse de una
    /// ejecución antigua, y después enseña qué se va a subir.
    /// </summary>
    public async Task CheckAndPushAsync()
    {
        // Con otra acción en marcha o un cuadro abierto, basta con haber mostrado la ventana.
        if (_c.IsRunning || _actionCts is not null || !CanFocus) return;

        var previous = _c.LastRunTime;
        await _c.RunAsync("comprobación", RunMode.Check);
        if (_c.LastRunTime == previous || !CanFocus) return; // cancelada, fallida o sin git
        await PushAsync(_c.Results);
    }

    /// <summary>La dirección de repositorio que haya en el portapapeles, para proponerla; vacío si no hay.</summary>
    private static string RepoUrlInClipboard()
    {
        var clip = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
        var looksLikeRepo = (clip.StartsWith("https://") || clip.StartsWith("git@") || clip.StartsWith("ssh://"))
                            && RepoSetup.ValidateRemote("origin", clip) is null;
        return looksLikeRepo ? clip : "";
    }

    /// <summary>Pide la dirección (si no viene dada) y la carpeta, clona y añade el repositorio a la lista.</summary>
    private async Task CloneAsync(string url)
    {
        if (_c.Git is null && !await GitSetup.OfferInstallAsync(this, _c)) return;
        if (_c.Git is not { } git) return;
        Activate();
        if (IsBusy || _c.IsRunning)
        {
            MessageBox.Show(this, "Hay otra acción en marcha. Espera a que termine.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var parent = _c.Settings.Folders.FirstOrDefault(Directory.Exists) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        using var dlg = new CloneDialog(url.Length > 0 ? url : RepoUrlInClipboard(), parent, _c.Settings.Protocol);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var (source, folder) = (dlg.Url, dlg.Folder);
        await RunActionAsync($"Clonar en {Shell.Shorten(folder)}", async ct =>
        {
            var outcome = await new RepoSetup(git).CloneAsync(source, folder, ct);
            if (outcome.Ok) await _c.CheckRepoAsync(folder, ct);
            return outcome;
        });
    }

    private async Task NewRepoAsync()
    {
        if (_c.Git is null)
        {
            if (!await GitSetup.OfferInstallAsync(this, _c)) return;
        }
        var parent = _c.Settings.Folders.FirstOrDefault(Directory.Exists) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        using var dlg = new NewRepoDialog(parent + Path.DirectorySeparatorChar);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        await RunActionAsync($"Crear el repositorio {Shell.Shorten(dlg.Folder)}", ct =>
            _c.CreateRepoAsync(dlg.Folder, dlg.Branch, dlg.FirstCommit, dlg.Message, dlg.AddReadme, dlg.RemoteUrl, dlg.PushFirst, ct));
    }

    private async Task ManageRefsAsync(RepoResult r)
    {
        if (_c.Git is not { } git) return;
        using var dlg = new RefsForm(new RefManager(git, r.Path));
        dlg.ShowDialog(this);
        if (!dlg.Changed) return;

        await RefreshRowAsync(r.Path); // la rama actual o lo que queda por subir pueden haber cambiado
    }

    private async Task StashAsync(RepoResult r)
    {
        if (_c.Git is not { } git) return;
        using var dlg = new StashForm(new StashManager(git, r.Path), r.Path);
        dlg.ShowDialog(this);
        if (dlg.Changed) await RefreshRowAsync(r.Path);
    }

    private async Task UndoCommitAsync(RepoResult r)
    {
        if (_c.Git is not { } git) return;
        var setup = new RepoSetup(git);
        var (hash, subject, problem) = await setup.UndoableCommitAsync(r.Path);
        if (problem is not null)
        {
            MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var sure = MessageBox.Show(this, $"Se va a deshacer el último commit de:\n\n{r.Path}\n\n«{subject}»\n\nLos cambios no se pierden. ¿Continuar?",
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        if (!sure) return;
        await RunActionAsync($"Deshacer el último commit ({Shell.Name(r.Path)})", async ct =>
        {
            var outcome = await setup.UndoCommitAsync(r.Path, hash, ct);
            await _c.CheckRepoAsync(r.Path, ct);
            return outcome;
        });
    }

    private async Task CommitAsync(RepoResult r, string? title = null)
    {
        if (_c.Git is not { } git) return;
        var tree = new WorkingTree(git, r.Path);
        var changes = await tree.ChangesAsync();
        using var dlg = new CommitDialog(r.Path, changes, tree, new DiffReader(git, r.Path));
        if (title is not null) dlg.Text = title;
        if (dlg.ShowDialog(this) != DialogResult.OK)
        {
            // Si lo que hay ya no es lo que decía la lista, se pone al día.
            if (dlg.Discarded || changes.Count != r.ChangedFiles.Count) await RefreshRowAsync(r.Path);
            return;
        }

        // Con todo marcado se usa «add -A», que también sirve para cerrar una fusión a medias.
        var files = dlg.Files;
        var all = dlg.AllFiles;
        await RunActionAsync($"Hacer commit ({Shell.Name(r.Path)})", async ct =>
        {
            if (all) return await _c.CommitAsync(r.Path, dlg.Message, stageAll: true, ct);
            var outcome = await tree.CommitAsync(files, dlg.Message, ct);
            await _c.CheckRepoAsync(r.Path, ct);
            return outcome;
        });
    }

    /// <summary>Vuelve a comprobar un repositorio después de haberlo cambiado desde un cuadro.</summary>
    private Task RefreshRowAsync(string path) => RunActionAsync($"Comprobar {Shell.Name(path)}", async ct =>
    {
        await _c.CheckRepoAsync(path, ct);
        return new ActionOutcome(true, "");
    });

    private async Task AssignRemoteAsync(RepoResult r)
    {
        var remotes = await _c.RemotesAsync(r.Path);
        using var dlg = new RemoteDialog(r.Path, r.Branch, remotes);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (dlg.Remove)
        {
            await RunActionAsync($"Quitar el remoto '{dlg.RemoteName}' ({Shell.Name(r.Path)})", _ => _c.RemoveRemoteAsync(r.Path, dlg.RemoteName));
            return;
        }
        await RunActionAsync($"Asignar el remoto '{dlg.RemoteName}' ({Shell.Name(r.Path)})", ct =>
            _c.SetRemoteAsync(r.Path, dlg.RemoteName, dlg.Url, dlg.Fetch, dlg.PushFirst, ct));
    }

    private CancellationTokenSource? _actionCts;

    /// <summary>Hay una acción en marcha lanzada desde la ventana.</summary>
    public bool IsBusy => _actionCts is not null;

    public void CancelAction() => _actionCts?.Cancel();

    /// <summary>Marca la ventana como ocupada: barra de progreso, texto del paso actual y botón Cancelar.</summary>
    private CancellationToken BeginBusy(string title)
    {
        _actionCts = new CancellationTokenSource();
        _bar.Style = ProgressBarStyle.Marquee;
        _bar.MarqueeAnimationSpeed = 30;
        _bar.Visible = true;
        _status.Text = title + "…";
        SetRunningState(true);
        ActivityLog.Info("acción", title + "…");
        return _actionCts.Token;
    }

    private void EndBusy()
    {
        _actionCts?.Dispose();
        _actionCts = null;
        _bar.Style = ProgressBarStyle.Continuous;
        _bar.Visible = false;
        SetRunningState(false);
    }

    /// <summary>
    /// Ejecuta una acción mostrando su progreso. El éxito queda en la línea de estado y en la consola;
    /// un error abre un cuadro, porque es lo que no se puede pasar por alto.
    /// </summary>
    private async Task RunActionAsync(string title, Func<CancellationToken, Task<ActionOutcome>> work)
    {
        var ct = BeginBusy(title);
        ActionOutcome outcome;
        var cancelled = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try { outcome = await work(ct); }
        catch (OperationCanceledException) { cancelled = true; outcome = new(false, "Cancelado."); }
        catch (Exception ex) { outcome = new(false, ex.Message); }
        finally { EndBusy(); }

        if (cancelled)
        {
            ActivityLog.Warning("acción", $"⊘ {title}: cancelado");
            _status.Text = $"{title}: cancelado.";
            return;
        }

        NotifyIfAway(title, outcome.Ok, outcome.Message, clock);

        var first = outcome.Message.Split('\n')[0].Trim();
        if (outcome.Ok)
        {
            ActivityLog.Success("acción", $"✓ {title}");
            ActivityLog.Info("acción", outcome.Message);
            _status.Text = $"✓ {title}" + (first.Length > 0 ? ". " + first : "");
            return;
        }

        ActivityLog.Error("acción", $"✗ {title}");
        ActivityLog.Warning("acción", outcome.Message);
        _status.Text = $"✗ {title}: ha fallado.";
        MessageBox.Show(this, outcome.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    /// <summary>Solo si ha tardado y no se está mirando GitUpdater.</summary>
    private void NotifyIfAway(string what, bool ok, string message, System.Diagnostics.Stopwatch clock)
    {
        if (clock.Elapsed.TotalSeconds >= 5 && Form.ActiveForm is null) _c.Notify(Notices.ForAction(what, ok, message, _c.Settings));
    }

    private void ExcludeRepo(RepoResult r)
    {
        var ok = MessageBox.Show(this,
            $"GitUpdater dejará de actualizar:\n\n{r.Path}\n\nPodrás volver a incluirlo quitándolo de la lista de exclusiones en Ajustes.",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
        if (ok) _c.ExcludeRepo(r.Path);
    }

    public void OpenSettings()
    {
        if (_c.IsRunning || IsBusy || !CanFocus) return;
        using var dlg = new SettingsForm(_c.Settings.Clone(), _c);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _c.ApplySettings(dlg.Result);
        ReloadGrid(); // pueden haber cambiado los colores
    }
}
