namespace GitUpdater.Core;

/// <summary>La misma rama en un remoto, comparada con la del equipo.</summary>
/// <param name="Ahead">Commits de la local que el remoto no tiene.</param>
/// <param name="Behind">Commits del remoto que la local no tiene.</param>
public sealed record BranchRemote(GitRef Ref, int Ahead, int Behind)
{
    public string Summary => Ahead > 0 && Behind > 0 ? $"↑ {Ahead} ↓ {Behind}, han divergido"
        : Ahead > 0 ? $"↑ {Ahead} por subir" : Behind > 0 ? $"↓ {Behind} por bajar" : "al día";
}

/// <summary>Una rama tal como la piensa quien trabaja: la del equipo y sus copias en los remotos, juntas.</summary>
public sealed record BranchRow(string Name, GitRef? Local, IReadOnlyList<BranchRemote> Remotes)
{
    public bool Current => Local?.Current == true;

    /// <summary>La local seguía a una rama que ya no existe en el servidor.</summary>
    public bool Gone => Local is { Upstream.Length: > 0 } && Remotes.Count == 0;

    /// <summary>El lado con el último commit; si van a la par, el del equipo.</summary>
    public GitRef Newest => Remotes.Select(r => r.Ref).Aggregate(Local ?? Remotes[0].Ref, (best, r) => r.Date > best.Date ? r : best);

    public string Where => Local is null ? "Solo en el servidor" : Remotes.Count == 0 ? "Solo en tu PC" : "PC y servidor";

    public string State
    {
        get
        {
            if (Local is null) return "Sin descargar";
            if (Remotes.Count == 0) return Gone ? "Borrada en el servidor" : "Sin subir nunca";
            // Con un solo remoto y el mismo nombre no hace falta decir cuál.
            var text = string.Join(" · ", Remotes.Select(r =>
                r.Ref.Name != Name ? $"{r.Summary} ({r.Ref.Full})" : Remotes.Count > 1 ? $"{r.Ref.Remote} {r.Summary}" : r.Summary));
            return char.ToUpper(text[0]) + text[1..];
        }
    }

    /// <summary>
    /// Lo que se fusiona, compara o copia al elegir la fila: la rama local, salvo que no exista o que el remoto
    /// tenga commits que le faltan. En la actual basta con que le falte alguno.
    /// </summary>
    public GitRef Source => Local is null ? Remotes[0].Ref
        : Remotes.FirstOrDefault(r => r.Behind > 0 && (Local.Current || r.Ahead == 0))?.Ref ?? Local;
}
