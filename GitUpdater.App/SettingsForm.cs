using GitUpdater.Core;

namespace GitUpdater.App;

public sealed class SettingsForm : ThemedForm
{
    private readonly AppSettings _s;
    private readonly AppController _controller;

    private readonly ListBox _folders = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly NumericUpDown _depth = new() { Minimum = 0, Maximum = 10, Width = 60 };
    private readonly CheckBox _hidden = new() { Text = "Incluir carpetas ocultas y las que empiezan por punto", AutoSize = true };
    private readonly ListBox _exclusions = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly TextBox _gitPath = new() { Dock = DockStyle.Fill };
    private readonly Label _gitInfo = new() { AutoSize = true, MaximumSize = new Size(540, 0), Margin = new Padding(0, 4, 0, 0) };
    private readonly Button _installGit = new() { Text = "Descargar e instalar git…", AutoSize = true, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(0, 8, 0, 0) };
    private readonly CheckBox _startWithWindows = new() { Text = "Iniciar con Windows (queda en la bandeja del sistema)", AutoSize = true };
#if FULL
    private readonly CheckBox _toolUpdates = new() { Text = "Avisar si hay versiones nuevas de GitUpdater, git o .NET (una vez al día)", AutoSize = true };
#else
    private readonly CheckBox _toolUpdates = new() { Text = "Avisar si hay versiones nuevas de git o .NET (se mira una vez al día)", AutoSize = true };
#endif
    private readonly CheckBox _runOnStart = new() { Text = "Actualizar automáticamente al abrir GitUpdater", AutoSize = true };
    private readonly CheckBox _newBranches = new() { Text = "Al actualizar, crear también las ramas nuevas del servidor", AutoSize = true };
    private readonly CheckBox _warnShutdown = new() { Text = "Al apagar o cerrar sesión, avisar si quedan commits sin subir", AutoSize = true };
    private readonly CheckBox _shutdownChanges = new() { Text = "Avisar también de los cambios sin commit", AutoSize = true, Margin = new Padding(22, 3, 3, 3) };
    private readonly NumericUpDown _interval = new() { Minimum = 0, Maximum = 168, Width = 60 };
    private readonly ComboBox _protocol = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly Button _convert = new() { Text = "Cambiar los remotos de mis repositorios…", AutoSize = true, Enabled = false, Padding = new Padding(8, 2, 8, 2) };
    private readonly ComboBox _notify = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly NumericUpDown _threshold = new() { Minimum = 1, Maximum = 100000, Width = 70 };

    private readonly CheckBox _colorRows = new() { Text = "Colorear las filas de la lista según su estado", AutoSize = true };
    private readonly ComboBox _theme = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private Theme _shown = Themes.All[0];
    private bool _colorsShown;
    private readonly Dictionary<string, Button> _colors = new();

    // Cuenta de git (se aplica al momento, no con el botón Guardar: son ajustes de git, no de GitUpdater)
    private readonly Label _accountStatus = new() { AutoSize = true, MaximumSize = new Size(540, 0) };
    private readonly TextBox _userName = new() { Dock = DockStyle.Fill, Enabled = false };
    private readonly TextBox _userEmail = new() { Dock = DockStyle.Fill, Enabled = false };
    private readonly Button _saveIdentity = new() { Text = "Guardar nombre y correo", AutoSize = true, Enabled = false, Padding = new Padding(8, 2, 8, 2) };
    private readonly Label _helperInfo = new() { AutoSize = true, MaximumSize = new Size(540, 0) };
    private readonly Button _addCredentials = new() { Text = "Añadir credenciales (HTTPS)…", AutoSize = true, Enabled = false, Padding = new Padding(8, 2, 8, 2) };
    private readonly Button _enableManager = new() { Text = "Activar Git Credential Manager", AutoSize = true, Visible = false, Padding = new Padding(8, 2, 8, 2) };
    private readonly Label _accountResult = new() { AutoSize = true, MaximumSize = new Size(540, 0), Margin = new Padding(0, 10, 0, 0) };

    // Dónde está git si se encuentra solo (en el PATH o en las carpetas habituales de instalación).
    private string? _detectedGit = GitRunner.Locate(null);

    public AppSettings Result => _s;

    public SettingsForm(AppSettings settings, AppController controller)
    {
        _s = settings;
        _controller = controller;

        Text = "Ajustes de GitUpdater";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(600, 650);

        _protocol.Items.AddRange(new object[] { "El de cada dirección", "HTTPS", "SSH" });
        _protocol.SelectedIndexChanged += (_, _) => _convert.Enabled = _protocol.SelectedIndex > 0;
        _convert.Click += (_, _) =>
        {
            if (_controller.Git is not { } git) return;
            using var dlg = new ProtocolDialog(git, _controller.Results.Select(x => x.Path).ToList(), _protocol.SelectedIndex == (int)RemoteProtocol.Ssh);
            dlg.ShowDialog(this);
        };
#if FULL
        _notify.Items.AddRange(new object[] { "Nunca", "Solo si hay algo que hacer", "Al terminar siempre" });
#else
        _notify.Items.AddRange(new object[] { "Nunca", "Solo si hay problemas", "Al terminar siempre" });
#endif

        // Una sola tabla: pestañas arriba (ocupan todo lo que sobra) y botones abajo.
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 2 };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildSearchTab());
        tabs.TabPages.Add(BuildRunTab());
#if FULL
        tabs.TabPages.Add(BuildNotifyTab());
#endif
        tabs.TabPages.Add(BuildAccountTab());
        tabs.TabPages.Add(BuildAdvancedTab());
        tabs.TabPages.Add(BuildColorsTab());
        root.Controls.Add(tabs, 0, 0);

        var ok = new Button { Text = "Guardar", DialogResult = DialogResult.OK, AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        root.Controls.Add(buttons, 0, 1);
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(root);

        Load += async (_, _) =>
        {
            ToForm();
            await LoadAccountAsync();
        };
        FormClosing += (_, e) =>
        {
            if (DialogResult == DialogResult.OK && !FromForm()) e.Cancel = true;
        };
    }

    // ── Pestañas ─────────────────────────────────────────────────────────────────

    private void Exclude(string entry)
    {
        entry = entry.Trim();
        if (entry.Length == 0) return;
        var i = _exclusions.Items.Cast<string>().ToList().FindIndex(e => e.Equals(entry, StringComparison.OrdinalIgnoreCase));
        _exclusions.SelectedIndex = i >= 0 ? i : _exclusions.Items.Add(entry);
    }

    private TabPage BuildSearchTab()
    {
        var page = new TabPage("Dónde buscar") { Padding = new Padding(10) };
        var t = NewTable(page);

        t.Controls.Add(Hint("Carpetas en las que se buscan repositorios (se revisan también sus subcarpetas):"), 0, 0);
        t.SetColumnSpan(t.GetControlFromPosition(0, 0)!, 2);
        t.Controls.Add(_folders, 0, 1);

        var add = new Button { Text = "Añadir…", AutoSize = true };
        var remove = new Button { Text = "Quitar", AutoSize = true };
        var reset = new Button { Text = "Valores por defecto", AutoSize = true };
        var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        side.Controls.AddRange(new Control[] { add, remove, reset });
        t.Controls.Add(side, 1, 1);

        add.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Elige una carpeta donde buscar repositorios", UseDescriptionForTitle = true };
            if (dlg.ShowDialog(this) == DialogResult.OK && !_folders.Items.Cast<string>().Contains(dlg.SelectedPath, StringComparer.OrdinalIgnoreCase))
                _folders.Items.Add(dlg.SelectedPath);
        };
        remove.Click += (_, _) => { if (_folders.SelectedIndex >= 0) _folders.Items.RemoveAt(_folders.SelectedIndex); };
        Menus.Attach(_folders, menu =>
        {
            if (_folders.SelectedItem is not string chosen) return;
            menu.AddFolder(chosen);
            menu.Add(remove);
        });
        reset.Click += (_, _) =>
        {
            _folders.Items.Clear();
            foreach (var f in AppSettings.DefaultFolders()) _folders.Items.Add(f);
        };

        var depthRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        depthRow.Controls.Add(new Label { Text = "Niveles de subcarpetas a revisar:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        depthRow.Controls.Add(_depth);
        t.Controls.Add(depthRow, 0, 2);
        t.SetColumnSpan(depthRow, 2);

        t.Controls.Add(_hidden, 0, 3);
        t.SetColumnSpan(_hidden, 2);

        var excl = Hint("Carpetas que se excluyen: por su nombre (en cualquier sitio) o una ruta concreta.");
        excl.Margin = new Padding(0, 10, 0, 2);
        t.Controls.Add(excl, 0, 4);
        t.SetColumnSpan(excl, 2);
        t.Controls.Add(_exclusions, 0, 5);

        var addFolder = new Button { Text = "Añadir carpeta…", AutoSize = true };
        var addName = new Button { Text = "Añadir nombre…", AutoSize = true };
        var drop = new Button { Text = "Quitar", AutoSize = true, Enabled = false };
        var clear = new Button { Text = "Quitar todo", AutoSize = true };
        var exclSide = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        exclSide.Controls.AddRange(new Control[] { addFolder, addName, drop, clear });
        t.Controls.Add(exclSide, 1, 5);

        addFolder.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Elige una carpeta que no quieras revisar", UseDescriptionForTitle = true };
            if (_folders.Items.Count > 0) dlg.InitialDirectory = (string)(_folders.SelectedItem ?? _folders.Items[0]!);
            if (dlg.ShowDialog(this) == DialogResult.OK) Exclude(dlg.SelectedPath);
        };
        addName.Click += (_, _) =>
        {
            using var dlg = new ExcludeNameDialog();
            if (dlg.ShowDialog(this) == DialogResult.OK) Exclude(dlg.Value);
        };
        void Drop()
        {
            var i = _exclusions.SelectedIndex;
            if (i < 0) return;
            _exclusions.Items.RemoveAt(i);
            if (_exclusions.Items.Count > 0) _exclusions.SelectedIndex = Math.Min(i, _exclusions.Items.Count - 1);
            else drop.Enabled = false;
        }
        drop.Click += (_, _) => Drop();
        clear.Click += (_, _) => { _exclusions.Items.Clear(); drop.Enabled = false; };
        Menus.Attach(_exclusions, menu =>
        {
            if (_exclusions.SelectedItem is not string chosen) return;
            menu.Copy("Copiar", chosen);
            menu.Add(drop);
            menu.Add(clear);
        });
        _exclusions.SelectedIndexChanged += (_, _) => drop.Enabled = _exclusions.SelectedIndex >= 0;
        _exclusions.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) Drop(); };

        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        return page;
    }

#if FULL
    private static readonly int[] NotifyDurations = { 5, 10, 30, 0 };
    private readonly ComboBox _notifyStyle = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly ComboBox _notifySeconds = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly CheckBox _notifySound = new() { Text = "Con sonido", AutoSize = true };
    private readonly CheckBox _notifyQuiet = new() { Text = "No molestar con algo a pantalla completa", AutoSize = true };
    private readonly Dictionary<string, CheckBox> _notifyTasks = NotifyOptions.Tasks.ToDictionary(t => t.Key, t => new CheckBox { Text = t.Label, AutoSize = true });
    private readonly Dictionary<string, CheckBox> _notifyButtons = NotifyOptions.Buttons.ToDictionary(b => b.Key, b => new CheckBox { Text = b.Label, AutoSize = true });

    private TabPage BuildNotifyTab()
    {
        var page = new TabPage("Notificaciones") { Padding = new Padding(10) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        page.Controls.Add(flow);

        _notifyStyle.Items.AddRange(new object[] { "Notificación de Windows", "Mini barra junto al reloj" });
        _notifySeconds.Items.AddRange(new object[] { "5 segundos", "10 segundos", "30 segundos", "Hasta que la cierre" });
        Control Row(string label, Control field)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            row.Controls.Add(new Label { Text = label, AutoSize = false, Width = 140, Margin = new Padding(0, 6, 6, 0) });
            row.Controls.Add(field);
            return row;
        }
        flow.Controls.Add(Row("Estilo", _notifyStyle));
        flow.Controls.Add(Row("Cuándo avisar", _notify));
        flow.Controls.Add(Row("La barra se cierra", _notifySeconds));
        flow.Controls.Add(_notifySound);
        flow.Controls.Add(_notifyQuiet);
        flow.Controls.Add(Hint("Avisar al terminar:"));
        foreach (var box in _notifyTasks.Values) flow.Controls.Add(box);
        flow.Controls.Add(Hint("Botones:"));
        foreach (var box in _notifyButtons.Values) flow.Controls.Add(box);

        var test = new Button { Text = "Probar notificación", AutoSize = true, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(0, 10, 0, 0) };
        test.Click += (_, _) =>
        {
            var s = _s.Clone();
            NotifyFromForm(s);
            s.NotifyQuietFullscreen = false;
            _controller.Notify(new Notice("Actualización terminada", "3 actualizados · 2 por subir · 1 con problemas\nzeus: hay cambios sin guardar",
                true, 2, Notices.ButtonsFor(s, 2, 1)), s);
        };
        flow.Controls.Add(test);
        _notifyStyle.SelectedIndexChanged += (_, _) => _notifySeconds.Enabled = _notifyStyle.SelectedIndex == 1;
        return page;
    }

    private void NotifyToForm()
    {
        _notifyStyle.SelectedIndex = _s.NotifyStyle == NotifyOptions.BarStyle ? 1 : 0;
        _notifySeconds.Enabled = _notifyStyle.SelectedIndex == 1;
        _notifySeconds.SelectedIndex = Math.Max(0, Array.IndexOf(NotifyDurations, _s.NotifySeconds));
        _notifySound.Checked = _s.NotifySound;
        _notifyQuiet.Checked = _s.NotifyQuietFullscreen;
        foreach (var (key, box) in _notifyTasks) box.Checked = _s.NotifyTasks.Contains(key);
        foreach (var (key, box) in _notifyButtons) box.Checked = _s.NotifyButtons.Contains(key);
    }

    private void NotifyFromForm(AppSettings s)
    {
        s.NotifyStyle = _notifyStyle.SelectedIndex == 1 ? NotifyOptions.BarStyle : NotifyOptions.WindowsStyle;
        s.NotifySeconds = NotifyDurations[Math.Max(0, _notifySeconds.SelectedIndex)];
        s.NotifySound = _notifySound.Checked;
        s.NotifyQuietFullscreen = _notifyQuiet.Checked;
        s.NotifyTasks = _notifyTasks.Where(p => p.Value.Checked).Select(p => p.Key).ToList();
        s.NotifyButtons = _notifyButtons.Where(p => p.Value.Checked).Select(p => p.Key).ToList();
    }
#endif

    private TabPage BuildRunTab()
    {
        var page = new TabPage("Cuándo ejecutar") { Padding = new Padding(10) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        page.Controls.Add(flow);

        flow.Controls.Add(Hint("Con todo desactivado, GitUpdater solo actualiza cuando pulsas «Actualizar ahora» o eliges la opción en el icono de la bandeja."));
        flow.Controls.Add(Gap());
        flow.Controls.Add(_startWithWindows);
        flow.Controls.Add(Gap());
        flow.Controls.Add(_runOnStart);
        flow.Controls.Add(Gap());

        var interval = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        interval.Controls.Add(new Label { Text = "Repetir cada", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        interval.Controls.Add(_interval);
        interval.Controls.Add(new Label { Text = "horas mientras esté abierto (0 = no repetir)", AutoSize = true, Margin = new Padding(6, 6, 0, 0) });
        flow.Controls.Add(interval);
        flow.Controls.Add(Gap());

#if !FULL
        var notify = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        notify.Controls.Add(new Label { Text = "Notificar al terminar:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        notify.Controls.Add(_notify);
        flow.Controls.Add(notify);
        flow.Controls.Add(Gap());
#endif
        flow.Controls.Add(_toolUpdates);
        flow.Controls.Add(Gap());
        flow.Controls.Add(_newBranches);
        flow.Controls.Add(Gap());
        flow.Controls.Add(_warnShutdown);
        flow.Controls.Add(_shutdownChanges);
        _warnShutdown.CheckedChanged += (_, _) => _shutdownChanges.Enabled = _warnShutdown.Checked;
        return page;
    }

    private TabPage BuildAccountTab()
    {
        var page = new TabPage("Cuenta de git") { Padding = new Padding(10) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        page.Controls.Add(flow);

        flow.Controls.Add(Hint("Estos cambios se aplican al momento (son ajustes de git, no de GitUpdater)."));
        flow.Controls.Add(_accountStatus);

        var protocol = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 10, 0, 0) };
        protocol.Controls.Add(new Label { Text = "Protocolo preferido:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        protocol.Controls.Add(_protocol);
#if FULL
        var keys = new Button { Text = "Claves SSH…", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
        keys.Click += (_, _) =>
        {
            if (SshKeys.FindTools(_controller.Git?.Executable) is not { } tools)
            {
                MessageBox.Show(this, "No se encuentra ssh-keygen (viene con Git for Windows).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using var dlg = new SshKeysForm(_controller, new SshKeys(SshKeys.DefaultDirectory, tools));
            dlg.ShowDialog(this);
        };
        protocol.Controls.Add(keys);
#endif
        flow.Controls.Add(protocol);
        flow.Controls.Add(Hint("Se usa al clonar desde GitUpdater. Los repositorios que ya tienes solo cambian con este botón:"));
        flow.Controls.Add(_convert);

        var identity = new GroupBox { Text = "Tu identidad en git (se usa al hacer commits)", Width = 530, Height = 150, Margin = new Padding(0, 12, 0, 0) };
        var it = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 2, RowCount = 3 };
        it.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        it.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        it.Controls.Add(new Label { Text = "Nombre:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 0);
        it.Controls.Add(_userName, 1, 0);
        it.Controls.Add(new Label { Text = "Correo:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 1);
        it.Controls.Add(_userEmail, 1, 1);
        it.Controls.Add(_saveIdentity, 1, 2);
        identity.Controls.Add(it);
        flow.Controls.Add(identity);

        var creds = new GroupBox { Text = "Credenciales para subir y bajar de GitHub, GitLab…", Width = 530, Height = 180, Margin = new Padding(0, 12, 0, 0) };
        var ct = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8) };
        ct.Controls.Add(_helperInfo);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
        row.Controls.AddRange(new Control[] { _addCredentials, _enableManager });
        ct.Controls.Add(row);
        ct.Controls.Add(new Label
        {
            Text = "GitUpdater nunca guarda contraseñas ni tokens: se los entrega a git, que los guarda en el Administrador de credenciales de Windows. " +
                   "Con SSH no hace falta nada: se usan tus claves.",
            AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(0, 10, 0, 0), ForeColor = SystemColors.GrayText,
        });
        creds.Controls.Add(ct);
        flow.Controls.Add(creds);
        flow.Controls.Add(_accountResult);

        _saveIdentity.Click += async (_, _) => await SaveIdentityAsync();
        _addCredentials.Click += async (_, _) => await AddCredentialsAsync();
        _enableManager.Click += async (_, _) => await EnableManagerAsync();
        return page;
    }

    private readonly ComboBox _doubleClick = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };

    private readonly NumericUpDown _logDays = new() { Minimum = 1, Maximum = 365, Width = 70 };
    private readonly NumericUpDown _logMb = new() { Minimum = 5, Maximum = 1000, Width = 70 };

    private TabPage BuildAdvancedTab()
    {
        var page = new TabPage("Avanzado") { Padding = new Padding(10) };
        var t = NewTable(page);

        t.Controls.Add(Hint("Ruta de git.exe:"), 0, 0);
        t.SetColumnSpan(t.GetControlFromPosition(0, 0)!, 2);
        t.Controls.Add(_gitPath, 0, 1);
        var browse = new Button { Text = "Examinar…", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Filter = "git.exe|git.exe|Programas (*.exe)|*.exe", Title = "Selecciona git.exe" };
            if (dlg.ShowDialog(this) == DialogResult.OK) _gitPath.Text = dlg.FileName;
        };
        t.Controls.Add(browse, 1, 1);
        t.Controls.Add(_gitInfo, 0, 2);
        t.SetColumnSpan(_gitInfo, 2);
        _gitPath.TextChanged += (_, _) => UpdateGitInfo();

        _installGit.Click += async (_, _) => await InstallGitAsync();
        t.Controls.Add(_installGit, 0, 3);
        t.SetColumnSpan(_installGit, 2);

        var th = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 14, 0, 0), WrapContents = false };
        th.Controls.Add(new Label { Text = "Avisar si hay al menos", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        th.Controls.Add(_threshold);
        th.Controls.Add(new Label { Text = "archivos con cambios sin guardar", AutoSize = true, Margin = new Padding(6, 6, 0, 0) });
        t.Controls.Add(th, 0, 4);
        t.SetColumnSpan(th, 2);

        var dc = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 14, 0, 0), WrapContents = false };
        dc.Controls.Add(new Label { Text = "Doble clic en un repositorio:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        dc.Controls.Add(_doubleClick);
        t.Controls.Add(dc, 0, 5);
        t.SetColumnSpan(dc, 2);

        var logs = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 14, 0, 0), WrapContents = false };
        logs.Controls.Add(new Label { Text = "Guardar los registros", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        logs.Controls.Add(_logDays);
        logs.Controls.Add(new Label { Text = "días, hasta un máximo de", AutoSize = true, Margin = new Padding(6, 6, 6, 0) });
        logs.Controls.Add(_logMb);
        logs.Controls.Add(new Label { Text = "MB", AutoSize = true, Margin = new Padding(6, 6, 0, 0) });
        t.Controls.Add(logs, 0, 6);
        t.SetColumnSpan(logs, 2);

        for (var i = 0; i < 7; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return page;
    }

    private TabPage BuildColorsTab()
    {
        var page = new TabPage("Colores") { Padding = new Padding(10) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        page.Controls.Add(flow);
        var themeRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
        _theme.Items.Add("Automático (según Windows)");
        foreach (var t in Themes.All) _theme.Items.Add(t.Label);
        themeRow.Controls.Add(new Label { Text = "Tema", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) });
        themeRow.Controls.Add(_theme);
        flow.Controls.Add(themeRow);
        flow.Controls.Add(Hint("Al cambiar de tema la aplicación se reinicia."));
        flow.Controls.Add(_colorRows);
        flow.Controls.Add(Hint("Colores de las filas en el tema elegido. Pulsa uno para cambiarlo."));
        _theme.SelectedIndexChanged += (_, _) => ShowColors();

        var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 6, 0, 8) };
        foreach (var color in RowColors.All)
        {
            var swatch = new Button { Tag = "swatch", Text = "Repositorio de ejemplo", Width = 220, Height = 30, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
            swatch.Click += (_, _) =>
            {
                using var dlg = new ColorDialog { Color = swatch.BackColor, FullOpen = true };
                if (dlg.ShowDialog(this) == DialogResult.OK) SetSwatch(swatch, dlg.Color);
            };
            _colors[color.Key] = swatch;
            table.Controls.Add(new Label { Text = color.Label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 16, 0) });
            table.Controls.Add(swatch);
        }
        flow.Controls.Add(table);

        var reset = new Button { Text = "Restaurar los colores de serie", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
        reset.Click += (_, _) => { foreach (var c in RowColors.All) SetSwatch(_colors[c.Key], ColorTranslator.FromHtml(_shown.RowDefault(c.Key))); };
        flow.Controls.Add(reset);
        _colorRows.CheckedChanged += (_, _) => table.Enabled = reset.Enabled = _colorRows.Checked;
        return page;
    }

    private string ThemeKey => _theme.SelectedIndex <= 0 ? Themes.Auto : Themes.All[_theme.SelectedIndex - 1].Key;

    /// <summary>Guarda los colores que se estaban viendo y enseña los del tema elegido ahora.</summary>
    private void ShowColors()
    {
        KeepColors();
        _shown = Themes.Resolve(ThemeKey, Theming.SystemIsDark());
        var chosen = _s.ColorsOf(_shown.Key);
        foreach (var (key, swatch) in _colors) SetSwatch(swatch, ColorTranslator.FromHtml(RowColors.Of(chosen, key, _shown)));
        _colorsShown = true;
    }

    // Solo se guardan los cambiados, para que los demás sigan al color de serie. _s es una copia: cancelar no toca nada.
    private void KeepColors()
    {
        if (!_colorsShown) return;
        var changed = RowColors.All.Where(c => !Hex(_colors[c.Key].BackColor).Equals(_shown.RowDefault(c.Key), StringComparison.OrdinalIgnoreCase))
            .ToDictionary(c => c.Key, c => Hex(_colors[c.Key].BackColor));
        if (_shown.Key == Themes.Light) _s.StatusColors = changed;
        else _s.ThemeColors[_shown.Key] = changed;
    }

    private static void SetSwatch(Button swatch, Color color)
    {
        swatch.BackColor = color;
        swatch.ForeColor = Shell.TextOn(color);
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static TableLayoutPanel NewTable(TabPage page)
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        page.Controls.Add(t);
        return t;
    }

    private static Label Hint(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(540, 0), Margin = new Padding(0, 0, 0, 4) };
    private static Control Gap() => new Panel { Height = 8, Width = 1 };

    // ── Ruta de git ──────────────────────────────────────────────────────────────

    private bool IsDetected(string path) =>
        _detectedGit is not null && string.Equals(path.Trim(), _detectedGit, StringComparison.OrdinalIgnoreCase);

    private void UpdateGitInfo()
    {
        var text = _gitPath.Text.Trim();
        if (text.Length == 0)
            _gitInfo.Text = _detectedGit is null
                ? "No se ha encontrado git. Instálalo con el botón de abajo o indica aquí su ruta."
                : "Automática: se usará el git que se encuentre en el equipo.";
        else if (IsDetected(text))
            _gitInfo.Text = "Detectada automáticamente. Si git cambia de sitio, se volverá a buscar sola.";
        else if (!File.Exists(text))
            _gitInfo.Text = "Esa ruta no existe.";
        else
            _gitInfo.Text = "Ruta indicada por ti.";
        _gitInfo.ForeColor = _detectedGit is null && text.Length == 0 || text.Length > 0 && !File.Exists(text)
            ? Theming.Of(Theming.Current.Error)
            : SystemColors.GrayText;
        _installGit.Visible = _detectedGit is null;
    }

    private async Task InstallGitAsync()
    {
        if (!await GitSetup.OfferInstallAsync(this, _controller)) return;
        _detectedGit = GitRunner.Locate(null);
        if (_gitPath.Text.Trim().Length == 0) _gitPath.Text = _detectedGit ?? "";
        UpdateGitInfo();
        await LoadAccountAsync();
    }

    // ── Cuenta de git ────────────────────────────────────────────────────────────

    private async Task LoadAccountAsync()
    {
        var account = _controller.Account;
        if (account is null)
        {
            _accountStatus.Text = "No se ha encontrado git. Instálalo desde la pestaña Avanzado.";
            _accountStatus.ForeColor = Theming.Of(Theming.Current.Error);
            _helperInfo.Text = "";
            SetAccountEnabled(false);
            return;
        }

        try
        {
            var version = await account.VersionAsync();
            var name = await account.GetGlobalAsync("user.name");
            var email = await account.GetGlobalAsync("user.email");
            var helper = await account.CredentialHelperAsync();
            if (IsDisposed) return;

            _accountStatus.Text = $"git {version}  ·  {_controller.Git!.Executable}";
            _accountStatus.ForeColor = SystemColors.ControlText;
            _userName.Text = name;
            _userEmail.Text = email;
            ShowHelper(helper);
            SetAccountEnabled(true);
        }
        catch (Exception ex) when (!IsDisposed)
        {
            _accountStatus.Text = "No se pudo leer la configuración de git: " + ex.Message;
            _accountStatus.ForeColor = Theming.Of(Theming.Current.Error);
        }
    }

    private void ShowHelper(string helper)
    {
        if (helper.Length == 0)
        {
            _helperInfo.Text = "git no tiene ningún gestor de credenciales configurado, así que no puede recordar contraseñas ni tokens.";
            _helperInfo.ForeColor = Theming.Of(Theming.Current.Error);
        }
        else
        {
            _helperInfo.Text = $"Gestor de credenciales de git: {helper}" + (helper == "manager" ? " (Git Credential Manager)" : "");
            _helperInfo.ForeColor = SystemColors.ControlText;
        }
        _enableManager.Visible = helper.Length == 0;
        _addCredentials.Enabled = helper.Length > 0;
    }

    private void SetAccountEnabled(bool on)
    {
        _userName.Enabled = _userEmail.Enabled = _saveIdentity.Enabled = on;
        _addCredentials.Enabled = on && !_enableManager.Visible;
    }

    private void Report(ActionOutcome outcome, string? okText = null)
    {
        _accountResult.Text = outcome.Ok ? okText ?? outcome.Message : outcome.Message;
        _accountResult.ForeColor = outcome.Ok ? Theming.Of(Theming.Current.Success) : Theming.Of(Theming.Current.Error);
    }

    private async Task SaveIdentityAsync()
    {
        if (_controller.Account is not { } account) return;
        var a = await account.SetGlobalAsync("user.name", _userName.Text.Trim());
        var b = await account.SetGlobalAsync("user.email", _userEmail.Text.Trim());
        Report(a.Ok && b.Ok ? new ActionOutcome(true, "") : new ActionOutcome(false, a.Message + " " + b.Message), "Nombre y correo guardados en la configuración global de git.");
    }

    private async Task EnableManagerAsync()
    {
        if (_controller.Account is not { } account) return;
        var r = await account.EnableCredentialManagerAsync();
        Report(r, "Git Credential Manager activado.");
        if (r.Ok) ShowHelper(await account.CredentialHelperAsync());
    }

    private async Task AddCredentialsAsync()
    {
        if (_controller.Account is not { } account) return;
        using var dlg = new CredentialsDialog();
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Report(await account.StoreCredentialAsync(dlg.Host, dlg.User, dlg.Secret));
    }

    // ── Datos del formulario ─────────────────────────────────────────────────────

    private void ToForm()
    {
        foreach (var f in _s.Folders) _folders.Items.Add(f);
        _depth.Value = Math.Clamp(_s.Depth, 0, 10);
        _hidden.Checked = _s.IncludeHidden;
        foreach (var e in _s.Exclusions) _exclusions.Items.Add(e);
        // Vacío = automática: se enseña la ruta que se ha encontrado, pero no se guarda como fija.
        _gitPath.Text = _s.GitPath.Length > 0 ? _s.GitPath : _detectedGit ?? "";
        UpdateGitInfo();
        _startWithWindows.Checked = _s.StartWithWindows;
        _runOnStart.Checked = _s.RunOnStart;
#if FULL
        NotifyToForm();
#endif
        _logDays.Value = Math.Clamp(_s.LogKeepDays, 1, 365);
        _logMb.Value = Math.Clamp(_s.LogMaxMB, 5, 1000);
        _toolUpdates.Checked = _s.CheckToolUpdates;
        _interval.Value = Math.Clamp(_s.IntervalHours, 0, 168);
        _notify.SelectedIndex = (int)_s.Notify;
        foreach (var a in DoubleClickActions.All) _doubleClick.Items.Add(a.Label);
        _doubleClick.SelectedIndex = Math.Max(0, DoubleClickActions.All.ToList().FindIndex(a => a.Key == _s.DoubleClick));
        _protocol.SelectedIndex = (int)_s.Protocol;
        _newBranches.Checked = _s.DownloadNewBranches;
        _warnShutdown.Checked = _s.WarnOnShutdown;
        _shutdownChanges.Checked = _s.ShutdownIncludesChanges;
        _shutdownChanges.Enabled = _s.WarnOnShutdown;
        _threshold.Value = Math.Clamp(_s.DirtyWarningThreshold, 1, 100000);
        _colorRows.Checked = _s.ColorRows;
        _theme.SelectedIndex = _s.Theme == Themes.Auto ? 0 : 1 + Themes.All.ToList().IndexOf(Themes.Resolve(_s.Theme, false));
        ShowColors();
    }

    private bool FromForm()
    {
        var folders = _folders.Items.Cast<string>().ToList();
        if (folders.Count == 0)
        {
            MessageBox.Show(this, "Añade al menos una carpeta donde buscar.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        var git = _gitPath.Text.Trim();
        if (IsDetected(git)) git = ""; // es la automática: no se fija, para que siga buscándola sola
        if (git.Length > 0 && !File.Exists(git))
        {
            MessageBox.Show(this, "La ruta de git.exe no existe.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        _s.Folders = folders;
        _s.Depth = (int)_depth.Value;
        _s.IncludeHidden = _hidden.Checked;
        _s.Exclusions = _exclusions.Items.Cast<string>().ToList();
        _s.GitPath = git;
        _s.StartWithWindows = _startWithWindows.Checked;
        _s.RunOnStart = _runOnStart.Checked;
#if FULL
        NotifyFromForm(_s);
#endif
        _s.LogKeepDays = (int)_logDays.Value;
        _s.LogMaxMB = (int)_logMb.Value;
        _s.CheckToolUpdates = _toolUpdates.Checked;
        _s.IntervalHours = (int)_interval.Value;
        _s.Notify = (NotifyMode)Math.Max(0, _notify.SelectedIndex);
        _s.DoubleClick = DoubleClickActions.All[Math.Max(0, _doubleClick.SelectedIndex)].Key;
        _s.Protocol = (RemoteProtocol)Math.Max(0, _protocol.SelectedIndex);
        _s.DownloadNewBranches = _newBranches.Checked;
        _s.WarnOnShutdown = _warnShutdown.Checked;
        _s.ShutdownIncludesChanges = _shutdownChanges.Checked;
        _s.DirtyWarningThreshold = (int)_threshold.Value;
        _s.ColorRows = _colorRows.Checked;
        KeepColors();
        _s.Theme = ThemeKey;
        return true;
    }
}
