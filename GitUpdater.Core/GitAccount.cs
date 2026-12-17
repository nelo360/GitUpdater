namespace GitUpdater.Core;

/// <summary>
/// Configuración de git del usuario: nombre, correo y credenciales.
/// GitUpdater no guarda nunca contraseñas ni tokens: se los entrega al gestor de credenciales de git
/// (en Windows, Git Credential Manager, que usa el Administrador de credenciales del sistema).
/// </summary>
public sealed class GitAccount
{
    private readonly GitRunner _git;

    public GitAccount(GitRunner git) => _git = git;

    public async Task<string> VersionAsync(CancellationToken ct = default) =>
        (await _git.RunGlobalAsync(new[] { "--version" }, ct)).Text.Replace("git version ", "");

    /// <summary>Valor global (de ~/.gitconfig) de una clave, o "" si no existe.</summary>
    public async Task<string> GetGlobalAsync(string key, CancellationToken ct = default) =>
        (await _git.RunGlobalAsync(new[] { "config", "--global", "--get", key }, ct)).Text;

    /// <summary>Guarda (o, si el valor está vacío, borra) una clave global.</summary>
    public async Task<ActionOutcome> SetGlobalAsync(string key, string value, CancellationToken ct = default)
    {
        var args = value.Length == 0
            ? new[] { "config", "--global", "--unset", key }
            : new[] { "config", "--global", key, value };
        var r = await _git.RunGlobalAsync(args, ct);
        // --unset de una clave que no existe devuelve 5: no es un error para nosotros.
        return new(r.Ok || value.Length == 0 && r.ExitCode == 5, r.Message);
    }

    /// <summary>El gestor de credenciales configurado ("manager", "store"…), o "" si no hay ninguno.</summary>
    public async Task<string> CredentialHelperAsync(CancellationToken ct = default) =>
        (await _git.RunGlobalAsync(new[] { "config", "--get-all", "credential.helper" }, ct)).Lines.LastOrDefault() ?? "";

    public async Task<ActionOutcome> EnableCredentialManagerAsync(CancellationToken ct = default) =>
        await SetGlobalAsync("credential.helper", "manager", ct);

    /// <summary>Entrega un usuario y una contraseña (o token) al gestor de credenciales de git para ese servidor.</summary>
    public async Task<ActionOutcome> StoreCredentialAsync(string host, string user, string secret, string protocol = "https", CancellationToken ct = default)
    {
        host = host.Trim();
        user = user.Trim();
        if (host.Length == 0 || user.Length == 0 || secret.Length == 0)
            return new(false, "Indica el servidor, el usuario y la contraseña o el token.");

        // Un salto de línea o un carácter de control permitiría colar otras claves en el protocolo de credenciales.
        if (new[] { host, user, secret, protocol }.Any(s => s.Any(char.IsControl)))
            return new(false, "Los datos contienen caracteres no permitidos.");
        if (host.Contains('/') || host.Contains(' '))
            return new(false, "El servidor debe ser solo el nombre, por ejemplo github.com.");

        if ((await CredentialHelperAsync(ct)).Length == 0)
            return new(false, "git no tiene ningún gestor de credenciales configurado, así que no hay dónde guardarlas. Actívalo primero.");

        var input = $"protocol={protocol}\nhost={host}\nusername={user}\npassword={secret}\n\n";
        var r = await _git.RunGlobalAsync(new[] { "credential", "approve" }, ct, input);
        return r.Ok
            ? new(true, $"Credenciales de {user}@{host} entregadas a git. Se guardan en su gestor de credenciales, no en GitUpdater.")
            : new(false, "git no pudo guardarlas:\n" + r.Message);
    }
}
