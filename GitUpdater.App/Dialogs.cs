using GitUpdater.Core;

namespace GitUpdater.App;

public sealed record PushItem(RepoResult Repo, List<string> Commits);

/// <summary>Lista qué se va a subir a cada servidor y deja elegir los repositorios.</summary>
public sealed class PushDialog : ThemedForm
{
    private readonly IReadOnlyList<PushItem> _items;
    private readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    private readonly CommitList _commits = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
    private readonly FlowLayoutPanel _remotes = new() { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(0, 0, 0, 4) };
    private readonly Dictionary<string, bool> _choices = new();
    private readonly Label _where = new() { Dock = DockStyle.Top, Height = 40, AutoEllipsis = true, UseMnemonic = false };
    private readonly Button _ok = new() { AutoSize = true, Padding = new Padding(10, 2, 10, 2), DialogResult = DialogResult.OK };

    public PushDialog(IReadOnlyList<PushItem> items, GitRunner? git = null)
    {
        _items = items;
        Text = "Subir (push)";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimumSize = new Size(640, 360);
        ClientSize = new Size(820, 480);
        ShowInTaskbar = false;

        var hint = new Label
        {
            Text = "Se va a hacer un push normal (nunca forzado) de estos repositorios. Si el servidor tiene algo que tú no tienes, lo rechazará y no se perderá nada.",
            Dock = DockStyle.Top, AutoSize = false, Height = 40, Padding = new Padding(12, 10, 12, 0),
        };

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, Padding = new Padding(12, 0, 12, 0) };
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(_commits);
        split.Panel2.Controls.Add(_remotes);
        split.Panel2.Controls.Add(_where);
        _commits.Columns.Add("Commit", 80);
        _commits.Columns.Add("Mensaje (doble clic para abrirlo)", 400);
        if (git is not null)
            CommitLinks.Attach(_commits, git, i => new CommitRef(_items[_list.SelectedIndex].Repo.Path, i.Text));
        Menus.Attach(_list, menu =>
        {
            var index = _list.SelectedIndex;
            if (index < 0) return;
            menu.Add("Marcar solo este", () => { SetAll(false); _list.SetItemChecked(index, true); });
            menu.AddFolder(_items[index].Repo.Path);
        });
        HandleCreated += (_, _) => split.SplitterDistance = Math.Max(120, split.Width * 2 / 5);

        var cancel = new Button { Text = "Cancelar", AutoSize = true, Padding = new Padding(10, 2, 10, 2), DialogResult = DialogResult.Cancel };
        var all = new Button { Text = "Marcar todos", AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        var none = new Button { Text = "Quitar todos", AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        all.Click += (_, _) => SetAll(true);
        none.Click += (_, _) => SetAll(false);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(12) };
        buttons.Controls.AddRange(new Control[] { cancel, _ok, none, all });
        AcceptButton = _ok;
        CancelButton = cancel;

        Controls.Add(split);
        Controls.Add(hint);
        Controls.Add(buttons);

        foreach (var item in items)
            _list.Items.Add($"{Shell.Name(item.Repo.Path)}   ({item.Commits.Count} commit{(item.Commits.Count == 1 ? "" : "s")})", true);

        _list.SelectedIndexChanged += (_, _) => ShowCommits();
        _list.ItemCheck += (_, e) => BeginInvoke(UpdateButton);
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        UpdateButton();
    }

    public IReadOnlyList<RepoResult> Selected =>
        _list.CheckedIndices.Cast<int>().Select(i => _items[i].Repo).ToList();

    /// <summary>Lo que el usuario ha marcado o desmarcado («ruta|remoto» → sí o no), para recordarlo.</summary>
    public IReadOnlyDictionary<string, bool> Choices => _choices;

    /// <summary>Los remotos a los que subir ese repositorio, o null si solo tiene uno.</summary>
    public IReadOnlyList<string>? RemotesFor(RepoResult r) => r.Remotes.Count < 2 ? null
        : r.Remotes.Where(x => x.Behind == 0 && Ticked(r, x)).Select(x => x.Name).ToList();

    private bool Ticked(RepoResult r, RemoteState x) => _choices.TryGetValue(Remotes.Key(r.Path, x.Name), out var v) ? v : x.Included;

    private void SetAll(bool value)
    {
        for (var i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, value);
    }

    private void UpdateButton()
    {
        var n = _list.CheckedItems.Count;
        _ok.Text = n == 1 ? "Subir 1 repositorio" : $"Subir {n} repositorios";
        _ok.Enabled = n > 0;
    }

    private void ShowCommits()
    {
        _commits.Items.Clear();
        foreach (Control old in _remotes.Controls.Cast<Control>().ToList()) old.Dispose();
        if (_list.SelectedIndex < 0) { _where.Text = ""; return; }
        var item = _items[_list.SelectedIndex];
        if (item.Repo.Remotes.Count > 1)
            foreach (var remote in item.Repo.Remotes)
            {
                var box = new CheckBox
                {
                    Text = $"Subir a {remote.Name} ({RemoteUrl.Server(remote.Url)}): {remote.Summary}", AutoSize = true, UseMnemonic = false,
                    Enabled = remote.Behind == 0, Checked = remote.Behind == 0 && Ticked(item.Repo, remote),
                };
                box.CheckedChanged += (_, _) => _choices[Remotes.Key(item.Repo.Path, remote.Name)] = box.Checked;
                _remotes.Controls.Add(box);
            }
        _where.Text = $"{Shell.Shorten(item.Repo.Path)}\nRama: {item.Repo.Branch}" + (item.Repo.Remotes.Count < 2 && item.Repo.Servers.Count > 0 ? $"   ·   {item.Repo.RemoteLabel(item.Repo.Servers.Keys.First())}" : "") + (item.Commits.Count == 0 ? "  (no se ha podido leer la lista)" : "");
        foreach (var line in item.Commits)
        {
            // Cada línea llega como «hash mensaje (autor)».
            var parts = line.Split(' ', 2);
            _commits.Items.Add(new ListViewItem(new[] { parts[0], parts.Length > 1 ? parts[1] : "" }));
        }
    }
}

/// <summary>Para elegir a qué rama remota debe seguir la rama actual cuando la anterior ya no existe.</summary>
public sealed class BranchDialog : ThemedForm
{
    private readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly CheckBox _none = new() { Text = "No seguir ninguna rama remota", AutoSize = true, Margin = new Padding(0, 8, 0, 0) };

    /// <summary>La rama elegida (por ejemplo «origin/main»).</summary>
    public string? Chosen => _list.SelectedItem as string;

    /// <summary>El usuario ha pedido que la rama no siga a ninguna rama remota.</summary>
    public bool Unset => _none.Checked;

    public BranchDialog(string repoPath, string branch, IEnumerable<string> remoteBranches)
    {
        Text = "Elegir rama remota — " + Shell.Name(repoPath);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(520, 380);

        var info = new Label
        {
            Text = $"La rama remota de '{branch}' ya no existe en el servidor.\n{repoPath}\n\nElige a qué rama remota debe seguir:",
            Dock = DockStyle.Top, Height = 80, Padding = new Padding(12, 10, 12, 0),
        };
        foreach (var b in remoteBranches) _list.Items.Add(b);
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        _none.CheckedChanged += (_, _) => _list.Enabled = !_none.Checked;

        var middle = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 0), ColumnCount = 1, RowCount = 2 };
        middle.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        middle.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        middle.Controls.Add(_list, 0, 0);
        middle.Controls.Add(_none, 0, 1);

        var ok = new Button { Text = "Aceptar", AutoSize = true, Padding = new Padding(10, 2, 10, 2), DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancelar", AutoSize = true, Padding = new Padding(10, 2, 10, 2), DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(12) };
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        AcceptButton = ok;
        CancelButton = cancel;
        FormClosing += (_, e) =>
        {
            if (DialogResult == DialogResult.OK && !_none.Checked && _list.SelectedItem is null)
            {
                e.Cancel = true;
                MessageBox.Show(this, "Elige una rama de la lista, o marca «No seguir ninguna rama remota».", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };

        Controls.Add(middle);
        Controls.Add(info);
        Controls.Add(buttons);
    }
}

/// <summary>Pide el usuario y la contraseña (o token) de un servidor. No guarda nada: quien lo llama se los entrega a git.</summary>
public sealed class CredentialsDialog : ThemedForm
{
    private readonly TextBox _host = new() { Text = "github.com", Dock = DockStyle.Fill };
    private readonly TextBox _user = new() { Dock = DockStyle.Fill };
    private readonly TextBox _secret = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };

    public string Host => _host.Text.Trim();
    public string User => _user.Text.Trim();
    public string Secret => _secret.Text;

    public CredentialsDialog()
    {
        Text = "Añadir credenciales";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(480, 290);

        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 4 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.Controls.Add(Lbl("Servidor:"), 0, 0); table.Controls.Add(_host, 1, 0);
        table.Controls.Add(Lbl("Usuario:"), 0, 1); table.Controls.Add(_user, 1, 1);
        table.Controls.Add(Lbl("Contraseña o token:"), 0, 2); table.Controls.Add(_secret, 1, 2);
        var note = new Label
        {
            Text = "Para GitHub y GitLab usa un token de acceso personal en lugar de la contraseña.\n\n" +
                   "GitUpdater no guarda estos datos: se los entrega a git, que los guarda en su gestor de credenciales " +
                   "(el Administrador de credenciales de Windows). Para SSH no hace falta nada de esto: se usan tus claves.",
            AutoSize = true, MaximumSize = new Size(440, 0), Margin = new Padding(0, 12, 0, 0), ForeColor = SystemColors.GrayText,
        };
        table.Controls.Add(note, 0, 3);
        table.SetColumnSpan(note, 2);

        var ok = new Button { Text = "Guardar en git", AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        var cancel = new Button { Text = "Cancelar", AutoSize = true, Padding = new Padding(10, 2, 10, 2), DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) =>
        {
            if (Host.Length == 0 || User.Length == 0 || Secret.Length == 0)
            {
                MessageBox.Show(this, "Rellena el servidor, el usuario y la contraseña o el token.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DialogResult = DialogResult.OK;
        };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(12) };
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(table);
        Controls.Add(buttons);
    }

    private static Label Lbl(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) };
}

/// <summary>Pide el nombre de una carpeta que excluir, proponiendo las habituales.</summary>
public sealed class ExcludeNameDialog : ThemedForm
{
    private readonly ComboBox _name = new() { Width = 260 };

    public string Value => _name.Text.Trim();

    public ExcludeNameDialog()
    {
        DialogKit.Setup(this, "Excluir por nombre", new Size(420, 130));
        _name.Items.AddRange(new object[] { "node_modules", "bin", "obj", "dist", "build", "vendor", "target", ".venv" });
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12, 16, 12, 0), WrapContents = false };
        row.Controls.Add(DialogKit.Lbl("Nombre:"));
        row.Controls.Add(_name);
        var ok = DialogKit.Btn("Añadir", DialogResult.OK);
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        ok.Enabled = false;
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(row);
        Controls.Add(DialogKit.Buttons(cancel, ok));
        _name.TextChanged += (_, _) => ok.Enabled = Value.Length > 0 && Value.IndexOfAny(new[] { '\\', '/' }) < 0;
    }
}

internal static class DialogKit
{
    public static Button Btn(string text, DialogResult result = DialogResult.None) =>
        new() { Text = text, AutoSize = true, Padding = new Padding(10, 2, 10, 2), DialogResult = result };

    public static Label Lbl(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) };

    public static void Setup(Form f, string title, Size client)
    {
        f.Text = title;
        f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        f.StartPosition = FormStartPosition.CenterParent;
        f.FormBorderStyle = FormBorderStyle.FixedDialog;
        f.MaximizeBox = f.MinimizeBox = false;
        f.ShowInTaskbar = false;
        f.ClientSize = client;
    }

    public static FlowLayoutPanel Buttons(params Control[] rightToLeft)
    {
        var p = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(12) };
        p.Controls.AddRange(rightToLeft);
        return p;
    }

    public static void Warn(IWin32Window owner, string text) =>
        MessageBox.Show(owner, text, "GitUpdater", MessageBoxButtons.OK, MessageBoxIcon.Information);
}

/// <summary>Crea una carpeta de repositorio nueva (o inicializa una existente), con primer commit y remoto opcionales.</summary>
public sealed class NewRepoDialog : ThemedForm
{
    private readonly TextBox _folder = new() { Dock = DockStyle.Fill };
    private readonly TextBox _branch = new() { Text = "main", Width = 140, Anchor = AnchorStyles.Left };
    private readonly CheckBox _readme = new() { Text = "Crear un README.md (si no hay uno)", AutoSize = true };
    private readonly CheckBox _commit = new() { Text = "Hacer un primer commit con todo lo que haya en la carpeta", AutoSize = true, Checked = true };
    private readonly TextBox _message = new() { Text = "Primer commit", Dock = DockStyle.Fill };
    private readonly TextBox _remote = new() { Dock = DockStyle.Fill, PlaceholderText = "https://github.com/usuario/repo.git  (opcional)" };
    private readonly CheckBox _push = new() { Text = "Subir la rama al remoto y enlazarla (push)", AutoSize = true, Enabled = false };

    public string Folder => _folder.Text.Trim();
    public string Branch => _branch.Text.Trim();
    public bool AddReadme => _readme.Checked;
    public bool FirstCommit => _commit.Checked;
    public string Message => _message.Text.Trim();
    public string RemoteUrl => _remote.Text.Trim();
    public bool PushFirst => _push.Checked && _push.Enabled;

    public NewRepoDialog(string suggestedParent)
    {
        DialogKit.Setup(this, "Nuevo repositorio", new Size(600, 400));
        _folder.Text = suggestedParent;

        var browse = DialogKit.Btn("Examinar…");
        browse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Elige o crea la carpeta del repositorio", UseDescriptionForTitle = true, ShowNewFolderButton = true };
            if (Directory.Exists(_folder.Text)) dlg.InitialDirectory = _folder.Text;
            if (dlg.ShowDialog(this) == DialogResult.OK) _folder.Text = dlg.SelectedPath;
        };

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 3, RowCount = 8 };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var hint = new Label
        {
            Text = "Elige una carpeta nueva (se crea) o una que ya tenga archivos (se inicializa sin tocarlos).",
            AutoSize = true, MaximumSize = new Size(560, 0), Margin = new Padding(0, 0, 0, 8),
        };
        t.Controls.Add(hint, 0, 0); t.SetColumnSpan(hint, 3);
        t.Controls.Add(DialogKit.Lbl("Carpeta:"), 0, 1); t.Controls.Add(_folder, 1, 1); t.Controls.Add(browse, 2, 1);
        t.Controls.Add(DialogKit.Lbl("Rama inicial:"), 0, 2); t.Controls.Add(_branch, 1, 2);
        t.Controls.Add(_readme, 1, 3);
        t.Controls.Add(_commit, 1, 4);
        t.Controls.Add(DialogKit.Lbl("Mensaje:"), 0, 5); t.Controls.Add(_message, 1, 5);
        t.Controls.Add(DialogKit.Lbl("Remoto (origin):"), 0, 6); t.Controls.Add(_remote, 1, 6);
        t.Controls.Add(_push, 1, 7);

        _commit.CheckedChanged += (_, _) => _message.Enabled = _commit.Checked;
        _remote.TextChanged += (_, _) => { _push.Enabled = _remote.Text.Trim().Length > 0; if (!_push.Enabled) _push.Checked = false; };

        var ok = DialogKit.Btn("Crear");
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        ok.Click += (_, _) =>
        {
            if (Folder.Length == 0 || !Path.IsPathFullyQualified(Folder)) { DialogKit.Warn(this, "Indica la ruta completa de la carpeta."); return; }
            if (FirstCommit && Message.Length == 0) { DialogKit.Warn(this, "Escribe el mensaje del primer commit."); return; }
            if (RemoteUrl.Length > 0 && RepoSetup.ValidateRemote("origin", RemoteUrl) is { } why) { DialogKit.Warn(this, why); return; }
            DialogResult = DialogResult.OK;
        };
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(t);
        Controls.Add(DialogKit.Buttons(cancel, ok));
    }
}

/// <summary>Asigna, cambia o quita los repositorios remotos.</summary>
public sealed class RevertDialog : ThemedForm
{
    private readonly RadioButton _each = new() { Text = "Un commit por cada uno (se ve qué se deshizo)", AutoSize = true, Checked = true };
    private readonly RadioButton _one = new() { Text = "Un solo commit con todo", AutoSize = true };

    public bool Single => _one.Checked;

    public RevertDialog(string repoName, RevertPreview preview)
    {
        DialogKit.Setup(this, "Revertir commits — " + repoName, new Size(620, 400));
        var count = preview.Commits.Count;
        var info = new Label
        {
            Text = $"Se anularán los cambios de {(count == 1 ? "este commit" : $"estos {count} commits")} en la rama '{preview.Branch}' " +
                   "creando un commit nuevo. No se borra historial ni se sube nada.",
            Dock = DockStyle.Top, AutoSize = true, MaximumSize = new Size(596, 0), Padding = new Padding(0, 0, 0, 8),
        };
        if (count > 1) info.Text = info.Text.Replace("creando un commit nuevo", "con commits nuevos");

        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable };
        list.Columns.Add("Commit", 80);
        list.Columns.Add("Mensaje", 370);
        list.Columns.Add("Autor", 120);
        foreach (var c in preview.Commits) list.Items.Add(new ListViewItem(new[] { c.ShortHash, c.Subject, c.Author }));

        var options = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(0, 8, 0, 0), Visible = count > 1 };
        options.Controls.AddRange(new Control[] { _each, _one });

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 12, 12, 0) };
        body.Controls.Add(list);
        body.Controls.Add(info);
        body.Controls.Add(options);

        var ok = DialogKit.Btn("Revertir", DialogResult.OK);
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(body);
        Controls.Add(DialogKit.Buttons(cancel, ok));
    }
}

public sealed class RemoteDialog : ThemedForm
{
    private readonly ComboBox _name = new() { Text = "origin", Width = 180, Anchor = AnchorStyles.Left };
    private readonly TextBox _url = new() { Dock = DockStyle.Fill, PlaceholderText = "https://github.com/usuario/repo.git  o  git@github.com:usuario/repo.git" };
    private readonly CheckBox _fetch = new() { Text = "Consultar el servidor y enlazar la rama si aún no sigue a ninguno", AutoSize = true, Checked = true };
    private readonly CheckBox _push = new() { Text = "Subir la rama actual (push)", AutoSize = true };

    public string RemoteName => _name.Text.Trim();
    public string Url => _url.Text.Trim();
    public bool Fetch => _fetch.Checked;
    public bool PushFirst => _push.Checked;

    /// <summary>Se ha pedido quitar el remoto elegido.</summary>
    public bool Remove { get; private set; }

    /// <param name="remotes">Los que ya tiene, el principal primero.</param>
    public RemoteDialog(string repoPath, string branch, IReadOnlyList<(string Name, string Url)> remotes)
    {
        DialogKit.Setup(this, "Repositorio remoto — " + Shell.Name(repoPath), new Size(600, 320));
        foreach (var r in remotes) _name.Items.Add(r.Name);
        if (remotes.Count > 0) { _name.Text = remotes[0].Name; _url.Text = remotes[0].Url; }

        var info = new Label
        {
            Text = (remotes.Count == 0 ? "Este repositorio no tiene remoto."
                    : "Elige un remoto para cambiar su dirección, o escribe un nombre nuevo para añadir otro.") +
                   (remotes.Count == 0 ? "" : "\nAhora: " + string.Join("   ·   ", remotes.Select(r => $"{r.Name} en {GitUpdater.Core.RemoteUrl.Server(r.Url)}"))) +
                   $"\n{repoPath}  (rama '{branch}')\n\nPega la dirección que te da GitHub, GitLab… al crear el repositorio vacío.",
            AutoSize = true, MaximumSize = new Size(560, 0), Margin = new Padding(0, 0, 0, 8),
        };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 5 };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.Controls.Add(info, 0, 0); t.SetColumnSpan(info, 2);
        t.Controls.Add(DialogKit.Lbl("Nombre:"), 0, 1); t.Controls.Add(_name, 1, 1);
        t.Controls.Add(DialogKit.Lbl("Dirección:"), 0, 2); t.Controls.Add(_url, 1, 2);
        t.Controls.Add(_fetch, 1, 3);
        t.Controls.Add(_push, 1, 4);
        _push.CheckedChanged += (_, _) => { if (_push.Checked) _fetch.Checked = true; };

        var ok = DialogKit.Btn("Asignar");
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        var remove = DialogKit.Btn("Quitar remoto…");
        void Pick()
        {
            var known = remotes.FirstOrDefault(r => r.Name == RemoteName);
            if (known.Name is not null) _url.Text = known.Url;
            else if (remotes.Any(r => r.Url == Url)) _url.Clear(); // era la de otro remoto
            remove.Enabled = known.Name is not null;
        }
        remove.Enabled = remotes.Count > 0;
        _name.TextChanged += (_, _) => Pick();
        _name.SelectedIndexChanged += (_, _) => Pick();
        ok.Click += (_, _) =>
        {
            if (RepoSetup.ValidateRemote(RemoteName, Url) is { } why) { DialogKit.Warn(this, why); return; }
            DialogResult = DialogResult.OK;
        };
        remove.Click += (_, _) =>
        {
            if (MessageBox.Show(this, $"Se quitará el remoto '{RemoteName}' de este repositorio. En el servidor no se borra nada.\n\n¿Quitarlo?",
                    "GitUpdater", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            Remove = true;
            DialogResult = DialogResult.OK;
        };
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(t);
        Controls.Add(DialogKit.Buttons(cancel, ok, remove));
    }
}

/// <summary>Hace un commit con los archivos marcados; también permite ver o descartar sus cambios.</summary>
public sealed class CommitDialog : ThemedForm
{
    private readonly TextBox _message = new() { Multiline = true, Dock = DockStyle.Fill, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical };
    private readonly CheckedListBox _files = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, Font = new Font("Consolas", 9f) };
    private readonly Label _count = new() { Dock = DockStyle.Top, Height = 38, AutoEllipsis = true };
    private readonly string _repoPath;

    public string Message => _message.Text.Trim();

    /// <summary>Los archivos marcados para el commit.</summary>
    public IReadOnlyList<FileChange> Files => _files.CheckedItems.Cast<FileChange>().ToList();

    public bool AllFiles => _files.CheckedItems.Count == _files.Items.Count;

    /// <summary>Se ha descartado algún cambio.</summary>
    public bool Discarded { get; private set; }

    public CommitDialog(string repoPath, IReadOnlyList<FileChange> changes, WorkingTree? tree = null, DiffReader? diffs = null)
    {
        _repoPath = repoPath;
        DialogKit.Setup(this, "Hacer commit — " + Shell.Name(repoPath), new Size(680, 540));
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimumSize = new Size(560, 420);
        MaximizeBox = true;

        var view = DialogKit.Btn("Ver cambios…");
        var discard = DialogKit.Btn("Descartar…");
        var toggle = DialogKit.Btn("Marcar o desmarcar todos");
        var tools = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        tools.Controls.AddRange(new Control[] { view, discard, toggle });

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, Padding = new Padding(12, 0, 12, 0) };
        split.Panel1.Controls.Add(_files);
        split.Panel1.Controls.Add(_count);
        split.Panel1.Controls.Add(tools);
        var msgPanel = new Panel { Dock = DockStyle.Fill };
        msgPanel.Controls.Add(_message);
        msgPanel.Controls.Add(new Label { Text = "Mensaje del commit:", Dock = DockStyle.Top, Height = 22, Padding = new Padding(0, 4, 0, 0) });
        split.Panel2.Controls.Add(msgPanel);
        HandleCreated += (_, _) => split.SplitterDistance = Math.Max(120, split.Height * 3 / 5);

        Fill(changes);
        _files.ItemCheck += (_, _) => { if (IsHandleCreated) BeginInvoke(ShowCount); };

        FileChange? Current() => _files.SelectedItem as FileChange;
        async Task View()
        {
            if (diffs is null || Current() is not { } f) return;
            await DiffForm.ShowAsync(this, f.Path, () => diffs.WorkingAsync(f.Paths.ToList()));
        }
        view.Enabled = diffs is not null && changes.Count > 0;
        discard.Enabled = tree is not null && changes.Count > 0;
        view.Click += async (_, _) => await View();
        _files.DoubleClick += async (_, _) => await View();
        toggle.Click += (_, _) =>
        {
            var check = !AllFiles;
            for (var i = 0; i < _files.Items.Count; i++) _files.SetItemChecked(i, check);
        };
        discard.Click += async (_, _) =>
        {
            if (tree is null || Current() is not { } f) return;
            var sure = MessageBox.Show(this,
                $"Se van a quitar los cambios sin guardar de:\n\n{f.Path}\n\nQuedará como en el último commit. Lo quitado se guarda en el stash por si lo necesitas.\n\n¿Descartar?",
                "GitUpdater", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            if (!sure) return;
            discard.Enabled = false;
            var outcome = await tree.DiscardAsync(new[] { f });
            if (!outcome.Ok) DialogKit.Warn(this, outcome.Message);
            else Discarded = true;
            Fill(await tree.ChangesAsync());
            discard.Enabled = _files.Items.Count > 0;
        };

        Menus.Attach(_files, menu =>
        {
            if (Current() is not { } f) return;
            menu.Add(view);
            menu.Add(discard);
            menu.AddFile(_repoPath, f.Path);
        });
        Menus.Attach(_files, menu => menu.AddChecks(_files));
        var ok = DialogKit.Btn("Hacer commit");
        var cancel = DialogKit.Btn("Cerrar", DialogResult.Cancel);
        ok.Click += (_, _) =>
        {
            if (Message.Length == 0) { DialogKit.Warn(this, "Escribe el mensaje del commit."); return; }
            if (_files.Items.Count > 0 && _files.CheckedItems.Count == 0) { DialogKit.Warn(this, "Marca al menos un archivo."); return; }
            DialogResult = DialogResult.OK;
        };
        CancelButton = cancel;
        Shown += (_, _) => _message.Focus();
        Controls.Add(split);
        Controls.Add(DialogKit.Buttons(cancel, ok));
    }

    private void Fill(IReadOnlyList<FileChange> changes)
    {
        _files.Items.Clear();
        foreach (var f in changes) _files.Items.Add(f, true);
        if (_files.Items.Count > 0) _files.SelectedIndex = 0;
        ShowCount();
    }

    private void ShowCount() => _count.Text = _files.Items.Count == 0
        ? $"{_repoPath}\nNo hay cambios sin guardar."
        : $"{_repoPath}\nCambios: {_files.CheckedItems.Count} de {_files.Items.Count} marcados para el commit.";
}

/// <summary>Barra de progreso con botón de cancelar para las descargas.</summary>
public sealed class ProgressDialog : ThemedForm
{
    private readonly Label _label = new() { Dock = DockStyle.Top, Height = 40, Padding = new Padding(12, 12, 12, 0) };
    private readonly ThemedProgress _bar = new() { Dock = DockStyle.Top, Height = 22, Style = ProgressBarStyle.Marquee, Margin = new Padding(12) };
    private readonly CancellationTokenSource _cts = new();

    public CancellationToken Token => _cts.Token;
    public IProgress<(long Done, long Total)> Progress { get; }

    public ProgressDialog(string text)
    {
        Text = "GitUpdater";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ControlBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(440, 140);
        _label.Text = text;

        var cancel = new Button { Text = "Cancelar", AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        cancel.Click += (_, _) => { cancel.Enabled = false; _label.Text = "Cancelando…"; _cts.Cancel(); };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(12) };
        buttons.Controls.Add(cancel);

        var barHost = new Panel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(12, 6, 12, 6) };
        _bar.Dock = DockStyle.Fill;
        barHost.Controls.Add(_bar);

        Controls.Add(barHost);
        Controls.Add(_label);
        Controls.Add(buttons);

        Progress = new Progress<(long Done, long Total)>(p =>
        {
            if (p.Total <= 0) return;
            _bar.Style = ProgressBarStyle.Continuous;
            _bar.Maximum = 1000;
            _bar.Value = (int)Math.Min(1000, p.Done * 1000 / p.Total);
            _label.Text = $"{_title}  {p.Done / 1048576.0:0.0} de {p.Total / 1048576.0:0.0} MB";
        });
        _title = text;
    }

    private string _title;

    public void SetTitle(string text) { _title = text; _label.Text = text; }
}

/// <summary>Clona un repositorio a partir de su dirección HTTPS o SSH.</summary>
public sealed class CloneDialog : ThemedForm
{
    private readonly TextBox _url = new() { Dock = DockStyle.Fill, PlaceholderText = "https://github.com/usuario/repo.git  o  git@github.com:usuario/repo.git" };
    private readonly ComboBox _protocol = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Anchor = AnchorStyles.Left };
    private readonly TextBox _parent = new() { Dock = DockStyle.Fill };
    private readonly TextBox _name = new() { Dock = DockStyle.Fill };
    private readonly Label _preview = new() { AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(440, 0), Margin = new Padding(3, 8, 3, 3) };
    private string _suggestedName = "";

    /// <summary>La dirección que se va a clonar, ya con el protocolo elegido.</summary>
    public string Url
    {
        get
        {
            var url = _url.Text.Trim();
            return _protocol.SelectedIndex == 0 ? url : RemoteUrl.ChangeProtocol(url, _protocol.SelectedIndex == 2) ?? url;
        }
    }

    public string Folder => Path.Combine(_parent.Text.Trim(), _name.Text.Trim());

    public CloneDialog(string url, string parent, RemoteProtocol preferred)
    {
        DialogKit.Setup(this, "Clonar repositorio", new Size(640, 270));
        _protocol.Items.AddRange(new object[] { "El de la dirección", "HTTPS", "SSH" });
        _protocol.SelectedIndex = (int)preferred;
        _parent.Text = parent;

        var browse = DialogKit.Btn("Examinar…");
        browse.Click += (_, _) =>
        {
            using var pick = new FolderBrowserDialog { Description = "Elige dónde clonar (se creará una carpeta dentro)", UseDescriptionForTitle = true, ShowNewFolderButton = true };
            if (Directory.Exists(_parent.Text)) pick.InitialDirectory = _parent.Text;
            if (pick.ShowDialog(this) == DialogResult.OK) _parent.Text = pick.SelectedPath;
        };

        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 0, Padding = new Padding(12, 12, 12, 0) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        void Row(string label, Control field, Control? extra = null)
        {
            var row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(DialogKit.Lbl(label), 0, row);
            table.Controls.Add(field, 1, row);
            if (extra is not null) table.Controls.Add(extra, 2, row);
            else table.SetColumnSpan(field, 2);
        }
        Row("Dirección:", _url);
        Row("Protocolo:", _protocol);
        Row("Clonar en:", _parent, browse);
        Row("Nombre de la carpeta:", _name);
        Row("", _preview);

        var ok = DialogKit.Btn("Clonar");
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, _) => Accept();
        Controls.Add(table);
        Controls.Add(DialogKit.Buttons(cancel, ok));

        _url.TextChanged += (_, _) => Sync();
        _protocol.SelectedIndexChanged += (_, _) => Sync();
        _parent.TextChanged += (_, _) => Sync();
        _name.TextChanged += (_, _) => Sync();
        _url.Text = url;
        Sync();
    }

    private void Sync()
    {
        // El nombre de la carpeta sigue a la dirección mientras no se haya escrito otro.
        if (_name.Text == _suggestedName)
        {
            _suggestedName = _url.Text.Trim().Length > 0 ? RepoSetup.FolderNameFor(_url.Text) : "";
            if (_name.Text != _suggestedName) _name.Text = _suggestedName;
        }
        _preview.Text = _url.Text.Trim().Length == 0 || _name.Text.Trim().Length == 0 ? "" : $"Se clonará {Url}\nen {Folder}";
    }

    private void Accept()
    {
        var name = _name.Text.Trim();
        var reason = RepoSetup.ValidateRemote("origin", _url.Text.Trim())
            ?? (!Path.IsPathFullyQualified(_parent.Text.Trim()) ? "Indica la ruta completa de la carpeta donde clonar." : null)
            ?? (name.Length == 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "El nombre de la carpeta no es válido." : null)
            ?? (File.Exists(Folder) || Directory.Exists(Folder) && Directory.EnumerateFileSystemEntries(Folder).Any() ? $"'{Folder}' ya existe y no está vacía." : null);
        if (reason is not null) { DialogKit.Warn(this, reason); return; }
        DialogResult = DialogResult.OK;
    }
}
