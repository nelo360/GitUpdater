using System.Globalization;

namespace GitUpdater.Core;

/// <summary>Unos cambios guardados en el stash.</summary>
public sealed record StashEntry(string Ref, string Hash, DateTime Date, string Message)
{
    public override string ToString() => $"{Date:dd/MM/yyyy HH:mm}  {Message}";
}

/// <summary>Guardar cambios a medias para recuperarlos después.</summary>
public sealed class StashManager
{
    private readonly GitRunner _git;
    private readonly string _repo;

    public StashManager(GitRunner git, string repo)
    {
        _git = git;
        _repo = repo;
    }

    private Task<GitResult> Git(CancellationToken ct, params string[] args) => _git.RunAsync(_repo, args, ct);

    public async Task<List<StashEntry>> ListAsync(CancellationToken ct = default)
    {
        var res = await Git(ct, "stash", "list", "--format=%gd%x1f%H%x1f%ct%x1f%gs");
        return res.Lines.Select(l => l.Split('\u001f', 4)).Where(f => f.Length == 4)
            .Select(f => new StashEntry(f[0], f[1], DateTimeOffset.FromUnixTimeSeconds(long.Parse(f[2], CultureInfo.InvariantCulture)).LocalDateTime, f[3]))
            .ToList();
    }

    /// <summary>Guarda todo lo que no está en un commit (también los archivos nuevos) y deja la carpeta limpia.</summary>
    public async Task<ActionOutcome> SaveAsync(string message, CancellationToken ct = default)
    {
        if ((await Git(ct, "status", "--porcelain")).Text.Length == 0) return new(false, "No hay cambios que guardar.");
        var args = new List<string> { "stash", "push", "--include-untracked" };
        if (message.Trim().Length > 0) args.AddRange(new[] { "-m", message.Trim() });
        var res = await Git(ct, args.ToArray());
        return res.Ok ? new(true, "Cambios guardados en el stash.") : new(false, "No se pudieron guardar:\n" + res.Message);
    }

    /// <summary>Devuelve los cambios a la carpeta. Con <paramref name="remove"/> los quita del stash si todo va bien.</summary>
    public async Task<ActionOutcome> RestoreAsync(StashEntry entry, bool remove, CancellationToken ct = default)
    {
        if (await Moved(entry, ct) is { } moved) return moved;
        var res = await Git(ct, "stash", remove ? "pop" : "apply", entry.Ref);
        return res.Ok
            ? new(true, remove ? "Cambios recuperados y quitados del stash." : "Cambios recuperados (siguen también en el stash).")
            : new(false, "No se pudieron recuperar del todo. Siguen guardados en el stash; si hay conflictos, resuélvelos en los archivos.\n" + res.Message);
    }

    public async Task<ActionOutcome> DropAsync(StashEntry entry, CancellationToken ct = default)
    {
        if (await Moved(entry, ct) is { } moved) return moved;
        var res = await Git(ct, "stash", "drop", entry.Ref);
        return res.Ok ? new(true, "Borrado del stash.") : new(false, "No se pudo borrar:\n" + res.Message);
    }

    public async Task<string> DiffAsync(StashEntry entry, CancellationToken ct = default)
    {
        var res = await Git(ct, "stash", "show", "--patch", "--include-untracked", "--no-color", "--no-ext-diff", "--no-textconv", entry.Hash);
        return res.Ok ? res.Stdout.TrimEnd() : "No se pudieron leer los cambios:\n" + res.Message;
    }

    /// <summary>Los números del stash se desplazan: se comprueba que «stash@{n}» siga siendo el elegido.</summary>
    private async Task<ActionOutcome?> Moved(StashEntry entry, CancellationToken ct) =>
        (await Git(ct, "rev-parse", "--verify", "--quiet", entry.Ref)).Text == entry.Hash
            ? null
            : new(false, "El stash ha cambiado mientras tanto. Vuelve a abrir la lista.");
}
