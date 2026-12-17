using GitUpdater.Core;

namespace GitUpdater.App;

public sealed class MainForm : Form
{
    private const string PullColumn = "Pull";
    private const string DateFormat = "dd/MM/yyyy HH:mm";

    private readonly AppController _c;

    private readonly Button _run = new() { Text = "Actualizar ahora", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
    private readonly Button _cancel = new() { Text = "Cancelar", AutoSize = true, Enabled = false, Padding = new Padding(8, 2, 8, 2) };
    private readonly Button _settings = new() { Text = "Ajustes…", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
    private readonly CheckBox _onlyAttention = new() { Text = "Solo lo que necesita atención", AutoSize = true, Margin = new Padding(16, 7, 0, 0) };
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Top, Height = 5, Visible = false, Style = ProgressBarStyle.Continuous };
    private readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0) };

    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _grid = new();
    private readonly TextBox _detail = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = SystemColors.Window };
    private readonly ListView _history = new() { View = View.Details, FullRowSelect = true, HideSelection = false, Dock = DockStyle.Fill, MultiSelect = false };
    private readonly TextBox _historyDetail = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, BackColor = SystemColors.Window };

    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _miStash = new("Guardar mis cambios (stash), hacer pull y devolverlos…");
    private readonly ToolStripMenuItem _miMerge = new("Fusionar con el remoto (merge)…");
    private readonly ToolStripMenuItem _miCopyCmd = new("Copiar comando sugerido");

    private List<RunRecord> _runs = new();

    public MainForm(AppController controller)
    {
        _c = controller;

        Text = "GitUpdater";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1040, 640);
        MinimumSize = new Size(760, 440);

        BuildLayout();
        BuildGrid();
        BuildMenu();
        BuildHistory();
        WireEvents();

        ReloadGrid();
        ReloadHistory();
        UpdateStatusText();
    }

    // ── Construcción de la ventana ───────────────────────────────────────────────

    private void BuildLayout()
    {
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 8, 8, 6), WrapContents = false };
        top.Controls.AddRange(new Control[] { _run, _cancel, _settings, _onlyAttention });

        var repos = new TabPage("Repositorios");
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 130));
        table.Controls.Add(_grid, 0, 0);
        table.Controls.Add(_detail, 0, 1);
        repos.Controls.Add(table);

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

        Controls.Add(_tabs);
        Controls.Add(bottom);
        Controls.Add(_bar);
        Controls.Add(top);
    }

    private void BuildGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.ReadOnly = true;
        _grid.RowHeadersVisible = false;
        _grid.MultiSelect = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.BackgroundColor = SystemColors.Window;
        _grid.BorderStyle = BorderStyle.None;
        _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Estado", HeaderText = "Estado", Width = 100 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Repo", HeaderText = "Repositorio", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 38 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rama", HeaderText = "Rama", Width = 110 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = PullColumn,
            HeaderText = "Último pull",
            Width = 120,
            HeaderCell = { ToolTipText = "Fecha del último pull que descargó cambios" },
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Detalle", HeaderText = "Detalle", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 38 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Avisos", HeaderText = "Avisos", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 24 });

        // La fecha se ordena como fecha, no como texto.
        _grid.SortCompare += (_, e) =>
        {
            if (e.Column.Name != PullColumn) return;
            var a = (_grid.Rows[e.RowIndex1].Tag as RepoResult)?.PulledAt;
            var b = (_grid.Rows[e.RowIndex2].Tag as RepoResult)?.PulledAt;
            e.SortResult = Nullable.Compare(a, b);
            e.Handled = true;
        };
    }

    private void BuildMenu()
    {
        var open = new ToolStripMenuItem("Abrir carpeta");
        open.Click += (_, _) => WithSelected(r => Shell.OpenFolder(r.Path));
        var term = new ToolStripMenuItem("Abrir terminal aquí");
        term.Click += (_, _) => WithSelected(r => Shell.OpenTerminal(r.Path));
        var code = new ToolStripMenuItem("Abrir en Visual Studio Code");
        code.Click += (_, _) => WithSelected(r =>
        {
            if (!Shell.OpenVsCode(r.Path))
                MessageBox.Show(this, "No se ha encontrado Visual Studio Code (el comando 'code' no está en el PATH).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
        var copyPath = new ToolStripMenuItem("Copiar ruta");
        copyPath.Click += (_, _) => WithSelected(r => Clipboard.SetText(r.Path));
        _miCopyCmd.Click += (_, _) => WithSelected(r => Clipboard.SetText(r.SuggestedCommand));

        _miStash.Click += async (_, _) => await WithSelectedAsync(StashAndPullAsync);
        _miMerge.Click += async (_, _) => await WithSelectedAsync(MergeAsync);
        var resolve = new ToolStripMenuItem("Resolver");
        resolve.DropDownItems.AddRange(new ToolStripItem[] { _miStash, _miMerge });

        var recheck = new ToolStripMenuItem("Volver a comprobar este repositorio");
        recheck.Click += async (_, _) => await WithSelectedAsync(async r => { await _c.RecheckAsync(r.Path); });
        var exclude = new ToolStripMenuItem("Excluir este repositorio…");
        exclude.Click += (_, _) => WithSelected(ExcludeRepo);

        _menu.Items.AddRange(new ToolStripItem[]
        {
            open, term, code, new ToolStripSeparator(), copyPath, _miCopyCmd, new ToolStripSeparator(),
            resolve, recheck, new ToolStripSeparator(), exclude,
        });
        _menu.Opening += (_, e) =>
        {
            var r = Selected();
            if (r is null) { e.Cancel = true; return; }
            _miStash.Enabled = r.HasLocalChanges && !_c.IsRunning;
            _miMerge.Enabled = r.CanMerge && !_c.IsRunning;
            _miCopyCmd.Enabled = r.SuggestedCommand.Length > 0;
            resolve.Enabled = !_c.IsRunning;
        };
        _grid.ContextMenuStrip = _menu;
    }

    private void BuildHistory()
    {
        _history.Columns.Add("Fecha", 130);
        _history.Columns.Add("Origen", 80);
        _history.Columns.Add("Revisados", 70, HorizontalAlignment.Right);
        _history.Columns.Add("Actualiz.", 65, HorizontalAlignment.Right);
        _history.Columns.Add("Problemas", 70, HorizontalAlignment.Right);
        _historyDetail.Font = new Font("Consolas", 9f);
    }

    private void WireEvents()
    {
        _run.Click += async (_, _) => await _c.RunAsync("manual");
        _cancel.Click += (_, _) => _c.Cancel();
        _settings.Click += (_, _) => OpenSettings();
        _onlyAttention.CheckedChanged += (_, _) => ReloadGrid();

        _grid.SelectionChanged += (_, _) => ShowDetail();
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) WithSelected(r => Shell.OpenFolder(r.Path)); };
        _grid.CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0) _grid.Rows[e.RowIndex].Selected = true;
        };
        _history.SelectedIndexChanged += (_, _) => ShowHistoryDetail();

        _c.RunStarted += (_, _) =>
        {
            _grid.Rows.Clear();
            _detail.Clear();
            _bar.Value = 0;
            _bar.Visible = true;
            SetRunningState(true);
            _status.Text = "Buscando repositorios…";
        };
        _c.ProgressChanged += (_, p) =>
        {
            _bar.Maximum = Math.Max(1, p.Total);
            _bar.Value = Math.Min(p.Done, _bar.Maximum);
            if (p.Last is not null && Passes(p.Last)) AddRow(p.Last);
            _status.Text = $"Actualizando… {p.Done} de {p.Total}";
        };
        _c.RunFinished += (_, _) => { FinishRun(); ReloadHistory(); };
        _c.RunCancelled += (_, _) => { FinishRun(); _status.Text = "Cancelado. Los resultados son parciales."; };
        _c.Failed += (_, msg) =>
        {
            FinishRun();
            MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
        _c.ResultsChanged += (_, _) => ReloadGrid();
    }

    // ── Estado y datos ───────────────────────────────────────────────────────────

    private void SetRunningState(bool running)
    {
        _run.Enabled = !running;
        _cancel.Enabled = running;
        _settings.Enabled = !running;
    }

    private void FinishRun()
    {
        _bar.Visible = false;
        SetRunningState(false);
        ReloadGrid();
        UpdateStatusText();
    }

    private void UpdateStatusText()
    {
        var rec = _c.LastRecord;
        if (_c.LastRunTime is not { } time || rec is null)
        {
            _status.Text = "Todavía no se ha ejecutado. Pulsa «Actualizar ahora».";
            return;
        }
        _status.Text = $"Última ejecución: {time:dd/MM/yyyy HH:mm} — {rec.Total} repositorios, {rec.Updated} actualizados, " +
                       $"{rec.UpToDate} al día, {rec.Skipped} omitidos, {rec.Problems} con problemas";
    }

    private bool Passes(RepoResult r) => !_onlyAttention.Checked || r.NeedsAttention;

    private void ReloadGrid()
    {
        var selected = Selected()?.Path;
        _grid.Rows.Clear();
        foreach (var r in _c.Results.Where(Passes).OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase)) AddRow(r);
        if (selected is not null)
            foreach (DataGridViewRow row in _grid.Rows)
                if (((RepoResult)row.Tag!).Path == selected) { row.Selected = true; break; }
        if (_grid.Rows.Count > 0 && _grid.SelectedRows.Count == 0) _grid.Rows[0].Selected = true;
        ShowDetail();
    }

    private void AddRow(RepoResult r)
    {
        var firstLine = r.Detail.Split('\n')[0].Trim();
        var i = _grid.Rows.Add(r.Status.Label(), Shell.Shorten(r.Path), r.Branch, r.PulledAt?.ToString(DateFormat) ?? "", firstLine, string.Join(" · ", r.Warnings));
        var row = _grid.Rows[i];
        row.Tag = r;
        row.DefaultCellStyle.BackColor = r.Status switch
        {
            RepoStatus.Updated => Color.FromArgb(230, 244, 234),
            RepoStatus.Skipped => Color.FromArgb(243, 243, 243),
            RepoStatus.Diverged => Color.FromArgb(255, 244, 214),
            RepoStatus.Conflict or RepoStatus.Error => Color.FromArgb(253, 227, 225),
            _ => SystemColors.Window,
        };
        row.DefaultCellStyle.SelectionBackColor = SystemColors.Highlight;
        row.DefaultCellStyle.SelectionForeColor = SystemColors.HighlightText;
    }

    private RepoResult? Selected() => _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as RepoResult : null;

    private void ShowDetail()
    {
        var r = Selected();
        if (r is null) { _detail.Clear(); return; }
        var lines = new List<string> { r.Path, $"Estado: {r.Status.Label()}" + (r.Branch.Length > 0 ? $"   Rama: {r.Branch}" : "") };
        if (r.PulledAt is { } pulled) lines.Add($"Último pull con cambios: {pulled.ToString(DateFormat)}");
        if (r.Detail.Length > 0) { lines.Add(""); lines.Add(r.Detail); }
        if (r.Warnings.Count > 0) { lines.Add(""); lines.AddRange(r.Warnings.Select(w => "⚠ " + w)); }
        if (r.Status.IsProblem() || r.Status == RepoStatus.Skipped) { lines.Add(""); lines.Add("Comando sugerido:  " + r.SuggestedCommand); }
        _detail.Text = string.Join(Environment.NewLine, lines.SelectMany(l => l.Split('\n')).Select(l => l.TrimEnd('\r')));
    }

    private void ReloadHistory()
    {
        _runs = HistoryStore.Load();
        _history.Items.Clear();
        foreach (var run in _runs)
        {
            var item = new ListViewItem(run.End.ToString("dd/MM/yyyy HH:mm"));
            item.SubItems.AddRange(new[] { run.Trigger, run.Total.ToString(), run.Updated.ToString(), run.Problems.ToString() });
            if (run.Problems > 0) item.ForeColor = Color.Firebrick;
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
            $"{run.Total} revisados · {run.Updated} actualizados · {run.UpToDate} al día · {run.Skipped} omitidos · {run.Problems} con problemas",
            "",
        };
        foreach (var r in run.Items)
        {
            lines.Add($"[{r.Status.Label()}] {r.Path}");
            foreach (var l in r.Detail.Split('\n', StringSplitOptions.RemoveEmptyEntries)) lines.Add("    " + l.TrimEnd('\r'));
            foreach (var w in r.Warnings) lines.Add("    ⚠ " + w);
        }
        if (run.Items.Count == 0) lines.Add("Todo estaba al día.");
        _historyDetail.Text = string.Join(Environment.NewLine, lines);
    }

    // ── Acciones ─────────────────────────────────────────────────────────────────

    private void WithSelected(Action<RepoResult> action)
    {
        if (Selected() is { } r) action(r);
    }

    private async Task WithSelectedAsync(Func<RepoResult, Task> action)
    {
        if (Selected() is { } r) await action(r);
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
        await RunActionAsync(() => _c.StashAndPullAsync(r.Path));
    }

    private async Task MergeAsync(RepoResult r)
    {
        var ok = MessageBox.Show(this,
            $"Se fusionarán los commits remotos con los locales de:\n\n{r.Path}\n\n" +
            "Se creará un commit de fusión. Antes se ha comprobado que no hay conflictos.\n\n¿Continuar?",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
        if (!ok) return;
        await RunActionAsync(() => _c.MergeAsync(r.Path));
    }

    private async Task RunActionAsync(Func<Task<ActionOutcome>> action)
    {
        UseWaitCursor = true;
        _run.Enabled = false;
        ActionOutcome outcome;
        try { outcome = await action(); }
        finally { UseWaitCursor = false; _run.Enabled = !_c.IsRunning; }
        MessageBox.Show(this, outcome.Message, Text, MessageBoxButtons.OK, outcome.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void ExcludeRepo(RepoResult r)
    {
        var ok = MessageBox.Show(this,
            $"GitUpdater dejará de actualizar:\n\n{r.Path}\n\nPodrás volver a incluirlo quitándolo de la lista de exclusiones en Ajustes.",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
        if (ok) _c.ExcludeRepo(r.Path);
    }

    private void OpenSettings()
    {
        using var dlg = new SettingsForm(_c.Settings.Clone());
        if (dlg.ShowDialog(this) == DialogResult.OK) _c.ApplySettings(dlg.Result);
    }
}
