#if FULL
using System.Diagnostics;
using GitUpdater.Core;

namespace GitUpdater.App;

/// <summary>Asistente para crear una clave SSH y enlazarla con el servidor. Solo en la versión completa.</summary>
public sealed class SshKeysForm : ThemedForm
{
    private readonly AppController _c;
    private readonly SshKeys _ssh;
    private readonly ListView _keys = new() { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Width = 640, Height = 110 };
    private readonly ComboBox _server = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly TextBox _host = new() { Width = 240 };
    private readonly Button _copy = DialogKit.Btn("Copiar clave pública");
    private readonly Button _page = DialogKit.Btn("Abrir la página de claves");
    private readonly Button _config = DialogKit.Btn("Usar esta clave para este servidor…");
    private readonly Button _test = DialogKit.Btn("Probar conexión");
    private readonly Button _agent = DialogKit.Btn("Recordar la frase de paso…");
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(640, 0), UseMnemonic = false, Margin = new Padding(3, 8, 3, 3) };

    public SshKeysForm(AppController controller, SshKeys ssh)
    {
        _c = controller;
        _ssh = ssh;
        DialogKit.Setup(this, "Claves SSH", new Size(680, 500));
        _keys.Columns.Add("Clave", 170);
        _keys.Columns.Add("Tipo", 80);
        _keys.Columns.Add("Comentario", 360);
        foreach (var s in SshKeys.Servers) _server.Items.Add(s.Label);

        FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
            row.Controls.AddRange(controls);
            return row;
        }
        Label Step(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 10, 3, 4) };

        var create = DialogKit.Btn("Crear una clave nueva…");
        var remotes = DialogKit.Btn("Pasar mis repositorios a SSH…");
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12, 4, 12, 4) };
        flow.Controls.Add(Step("1. Elige una clave que ya tengas o crea una nueva."));
        flow.Controls.Add(_keys);
        flow.Controls.Add(Row(create, _agent));
        flow.Controls.Add(Step("2. Elige el servidor."));
        flow.Controls.Add(Row(_server, _host));
        flow.Controls.Add(Step("3. Copia la clave pública y pégala en la página de claves de tu cuenta."));
        flow.Controls.Add(Row(_copy, _page, _config));
        flow.Controls.Add(Step("4. Comprueba que el servidor la acepta."));
        flow.Controls.Add(Row(_test, remotes));
        flow.Controls.Add(_status);

        var close = DialogKit.Btn("Cerrar", DialogResult.Cancel);
        CancelButton = close;
        Controls.Add(flow);
        Controls.Add(DialogKit.Buttons(close));

        _keys.SelectedIndexChanged += (_, _) => Enable();
        _server.SelectedIndexChanged += (_, _) =>
        {
            _host.Text = Server.Host;
            _host.ReadOnly = Server.Host.Length > 0;
            Enable();
        };
        _host.TextChanged += (_, _) => Enable();
        create.Click += async (_, _) => await CreateAsync();
        _copy.Click += (_, _) => { Clipboard.SetText(Key!.PublicText); Say("Clave pública copiada. La privada no sale de este equipo.", true); };
        _page.Click += (_, _) => Process.Start(new ProcessStartInfo(Server.KeysPage!) { UseShellExecute = true });
        _config.Click += (_, _) => AddToConfig();
        _test.Click += async (_, _) => await TestAsync();
        _agent.Click += async (_, _) => await UseAgentAsync();
        remotes.Click += (_, _) =>
        {
            if (_c.Git is not { } git) return;
            using var dlg = new ProtocolDialog(git, _c.Results.Select(x => x.Path).ToList(), true);
            dlg.ShowDialog(this);
        };

        Menus.Attach(_keys, menu =>
        {
            if (Key is not { } key) return;
            menu.Add(_copy);
            menu.Add("Mostrar en la carpeta", () => Menus.Reveal(key.PrivatePath + ".pub"));
        });
        _server.SelectedIndex = 0;
        Reload(null);
    }

    private SshKey? Key => _keys.SelectedItems.Count > 0 ? (SshKey)_keys.SelectedItems[0].Tag! : null;
    private SshServer Server => SshKeys.Servers[Math.Max(0, _server.SelectedIndex)];
    private string Host => _host.Text.Trim();

    private void Reload(string? select)
    {
        _keys.Items.Clear();
        foreach (var k in _ssh.List())
            _keys.Items.Add(new ListViewItem(new[] { k.Name, k.Type, k.Comment }) { Tag = k, Selected = k.Name == select });
        if (_keys.SelectedItems.Count == 0 && _keys.Items.Count > 0) _keys.Items[0].Selected = true;
        Enable();
    }

    private void Enable()
    {
        var host = SshKeys.IsValidHost(Host);
        _copy.Enabled = _agent.Enabled = Key is not null;
        _page.Enabled = Server.KeysPage is not null;
        _config.Enabled = _test.Enabled = Key is not null && host;
    }

    private void Say(string text, bool ok)
    {
        _status.Text = text;
        _status.ForeColor = Theming.Of(ok ? Theming.Current.Success : Theming.Current.Error);
    }

    private async Task CreateAsync()
    {
        var suggested = File.Exists(Path.Combine(_ssh.Directory, "id_ed25519")) ? "id_" + (Server.Host.Length > 0 ? Server.Label.ToLowerInvariant() : "git") : "id_ed25519";
        using var dlg = new NewSshKeyDialog(suggested, $"{Environment.UserName}@{Environment.MachineName}");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (dlg.WithPassphrase) Say("Escribe la frase de paso en la ventana de ssh-keygen (dos veces).", true);
        Enabled = false;
        ActionOutcome outcome;
        try { outcome = await _ssh.GenerateAsync(dlg.KeyName, dlg.Comment, dlg.WithPassphrase); }
        catch (Exception ex) { outcome = new(false, ex.Message); }
        finally { Enabled = true; }
        Reload(dlg.KeyName);
        Say(outcome.Ok && dlg.WithPassphrase ? outcome.Message + " Pulsa «Recordar la frase de paso…» para que GitUpdater pueda usarla." : outcome.Message, outcome.Ok);
    }

    private void AddToConfig()
    {
        if (Key is not { } key) return;
        if (MessageBox.Show(this, $"Se añadirá al final de {_ssh.ConfigPath}:\n\n{SshKeys.ConfigBlock(Host, Server.User, key.Name)}\n¿Continuar?",
                "Configurar SSH", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        var outcome = _ssh.AddHost(Host, Server.User, key.Name);
        Say(outcome.Message, outcome.Ok);
    }

    private async Task TestAsync()
    {
        if (Key is not { } key) return;
        Say($"Probando {Server.User}@{Host}…", true);
        _test.Enabled = false;
        try
        {
            var command = Environment.GetEnvironmentVariable("GIT_SSH_COMMAND");
            if (string.IsNullOrWhiteSpace(command) && _c.Account is { } account) command = await account.GetGlobalAsync("core.sshCommand");
            var ssh = _ssh.SshFor(command);
            var (result, output) = await SshKeys.TestAsync(ssh, Host, Server.User, key.PrivatePath);
            switch (result)
            {
                case SshTestResult.Ok:
                    Say("✓ El servidor acepta la clave. " + output, true);
                    break;
                case SshTestResult.Denied:
                    Say("El servidor no acepta la clave: comprueba que la pública está pegada en tu cuenta. Si tiene frase de paso, usa «Recordar la frase de paso…».", false);
                    break;
                case SshTestResult.UnknownHost:
                    // Aceptar un servidor nuevo es decisión del usuario, comprobando su huella.
                    if (MessageBox.Show(this, $"Es la primera vez que te conectas a {Host}. Se abrirá una ventana con su huella: compárala con la que publica el servidor y escribe «yes» solo si coincide.\n\n¿Abrirla?",
                            "Servidor nuevo", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/k \"\"{ssh}\" -T {Server.User}@{Host}\"") { UseShellExecute = true })!;
                        Say("Cuando la hayas aceptado, cierra esa ventana y vuelve a probar.", true);
                    }
                    else Say("Sin aceptar el servidor no se puede conectar.", false);
                    break;
                default:
                    Say("No se pudo conectar: " + output, false);
                    break;
            }
        }
        catch (Exception ex) { Say("No se pudo probar: " + ex.Message, false); }
        finally { Enable(); }
    }

    /// <summary>Activa el agente SSH de Windows, le entrega la clave y dice a git que use el SSH de Windows.</summary>
    private async Task UseAgentAsync()
    {
        if (Key is not { } key || _c.Account is not { } account) return;
        var add = Path.Combine(SshKeys.WindowsTools, "ssh-add.exe");
        var winSsh = Path.Combine(SshKeys.WindowsTools, "ssh.exe");
        if (!File.Exists(add) || !File.Exists(winSsh)) { Say("Windows no tiene instalado el cliente OpenSSH (Configuración > Características opcionales).", false); return; }
        var current = await account.GetGlobalAsync("core.sshCommand");
        if (MessageBox.Show(this, "Para usar una clave con frase de paso sin escribirla cada vez:\n\n" +
                "1. Se activa el servicio «ssh-agent» de Windows (pide permiso de administrador).\n" +
                $"2. Se abre una ventana donde escribes la frase de «{key.Name}».\n" +
                (current.Length == 0 ? "3. Se configura git (global) para usar el SSH de Windows." : "3. git ya tiene core.sshCommand configurado: no se cambia.") +
                "\n\n¿Continuar?", "Agente SSH", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            using (var service = Process.Start(new ProcessStartInfo("powershell.exe",
                "-NoProfile -Command \"Set-Service ssh-agent -StartupType Automatic -ErrorAction Stop; Start-Service ssh-agent -ErrorAction Stop\"")
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })!)
            {
                await service.WaitForExitAsync();
                if (service.ExitCode != 0) { Say("No se pudo activar el agente SSH de Windows.", false); return; }
            }
            var psi = new ProcessStartInfo(add) { UseShellExecute = false };
            psi.ArgumentList.Add(key.PrivatePath);
            using (var process = Process.Start(psi)!)
            {
                await process.WaitForExitAsync();
                if (process.ExitCode != 0) { Say("El agente no ha guardado la clave (¿frase incorrecta?).", false); return; }
            }
            if (current.Length == 0)
            {
                // BatchMode: en segundo plano ssh nunca se queda preguntando.
                var set = await account.SetGlobalAsync("core.sshCommand", winSsh.Replace('\\', '/') + " -o BatchMode=yes -o ConnectTimeout=20");
                if (!set.Ok) { Say(set.Message, false); return; }
                _c.RefreshGit();
            }
            Say("✓ El agente recuerda la clave." + (current.Length > 0 ? " git usa su propio core.sshCommand: comprueba que sea el SSH de Windows." : ""), true);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { Say("Se canceló el permiso de administrador.", false); }
        catch (Exception ex) { Say("No se pudo configurar el agente: " + ex.Message, false); }
    }
}

public sealed class NewSshKeyDialog : ThemedForm
{
    private readonly TextBox _name = new() { Width = 300 };
    private readonly TextBox _comment = new() { Width = 300 };
    private readonly RadioButton _none = new() { Text = "Sin frase de paso (funciona siempre; quien copie el archivo puede usarla)", AutoSize = true, Checked = true };
    private readonly RadioButton _with = new() { Text = "Con frase de paso (más segura; necesita el agente SSH de Windows)", AutoSize = true };

    public string KeyName => _name.Text.Trim();
    public string Comment => _comment.Text.Trim();
    public bool WithPassphrase => _with.Checked;

    public NewSshKeyDialog(string name, string comment)
    {
        DialogKit.Setup(this, "Crear clave SSH", new Size(520, 210));
        _name.Text = name;
        _comment.Text = comment;
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12) };
        t.Controls.Add(DialogKit.Lbl("Nombre:"), 0, 0);
        t.Controls.Add(_name, 1, 0);
        t.Controls.Add(DialogKit.Lbl("Comentario:"), 0, 1);
        t.Controls.Add(_comment, 1, 1);
        foreach (var (radio, row) in new[] { (_none, 2), (_with, 3) })
        {
            t.Controls.Add(radio, 0, row);
            t.SetColumnSpan(radio, 2);
        }
        var ok = DialogKit.Btn("Crear", DialogResult.OK);
        var cancel = DialogKit.Btn("Cancelar", DialogResult.Cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(t);
        Controls.Add(DialogKit.Buttons(cancel, ok));
        _name.TextChanged += (_, _) => ok.Enabled = SshKeys.IsValidName(KeyName);
    }
}
#endif
