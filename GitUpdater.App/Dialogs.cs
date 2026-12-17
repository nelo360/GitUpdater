using GitUpdater.Core;

namespace GitUpdater.App;

public sealed record PushItem(RepoResult Repo, List<string> Commits);

/// <summary>Lista qué se va a subir a cada servidor y deja elegir los repositorios.</summary>
public sealed class PushDialog : Form
{
    private readonly IReadOnlyList<PushItem> _items;
    private readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    private readonly TextBox _commits = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, BackColor = SystemColors.Window, Font = new Font("Consolas", 9f) };
    private readonly Button _ok = new() { AutoSize = true, Padding = new Padding(10, 2, 10, 2), DialogResult = DialogResult.OK };

    public PushDialog(IReadOnlyList<PushItem> items)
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
            _list.Items.Add($"{Shell.Shorten(item.Repo.Path)}   ({item.Commits.Count} commit{(item.Commits.Count == 1 ? "" : "s")})", true);

        _list.SelectedIndexChanged += (_, _) => ShowCommits();
        _list.ItemCheck += (_, e) => BeginInvoke(UpdateButton);
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        UpdateButton();
    }

    public IReadOnlyList<RepoResult> Selected =>
        _list.CheckedIndices.Cast<int>().Select(i => _items[i].Repo).ToList();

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
        if (_list.SelectedIndex < 0) { _commits.Clear(); return; }
        var item = _items[_list.SelectedIndex];
        var lines = new List<string> { item.Repo.Path, $"Rama: {item.Repo.Branch}", "", "Commits que se subirán:" };
        lines.AddRange(item.Commits.Select(c => "  " + c));
        if (item.Commits.Count == 0) lines.Add("  (no se ha podido leer la lista)");
        _commits.Text = string.Join(Environment.NewLine, lines);
    }
}

/// <summary>Para elegir a qué rama remota debe seguir la rama actual cuando la anterior ya no existe.</summary>
public sealed class BranchDialog : Form
{
    private readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly CheckBox _none = new() { Text = "No seguir ninguna rama remota", AutoSize = true, Margin = new Padding(0, 8, 0, 0) };

    /// <summary>La rama elegida (por ejemplo «origin/main»).</summary>
    public string? Chosen => _list.SelectedItem as string;

    /// <summary>El usuario ha pedido que la rama no siga a ninguna rama remota.</summary>
    public bool Unset => _none.Checked;

    public BranchDialog(string repoPath, string branch, IEnumerable<string> remoteBranches)
    {
        Text = "Elegir rama remota";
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
public sealed class CredentialsDialog : Form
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

/// <summary>Barra de progreso con botón de cancelar para las descargas.</summary>
public sealed class ProgressDialog : Form
{
    private readonly Label _label = new() { Dock = DockStyle.Top, Height = 40, Padding = new Padding(12, 12, 12, 0) };
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Top, Height = 22, Style = ProgressBarStyle.Marquee, Margin = new Padding(12) };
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
