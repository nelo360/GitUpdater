namespace GitUpdater.Core;

/// <summary>Cómo está la rama actual respecto a uno de los remotos. Solo se rellena cuando hay más de uno.</summary>
public sealed class RemoteState
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";

    /// <summary>El que sigue la rama actual: de él se baja.</summary>
    public bool Primary { get; set; }

    /// <summary>El remoto ya tiene esta rama.</summary>
    public bool Published { get; set; }
    public int Ahead { get; set; }
    public int Behind { get; set; }
    public bool Unreachable { get; set; }

    /// <summary>Se sube a él: lo que haya elegido el usuario o, si no, solo si ya tiene la rama.</summary>
    public bool Included { get; set; }

    public bool Pending => Included && Behind == 0 && (!Published || Ahead > 0);

    public string Summary =>
        (Unreachable ? "no se pudo consultar; la última vez: " : "") +
        (!Published ? "no tiene esta rama" : Behind > 0 ? $"tiene {Behind} commit(s) que no tienes" : Ahead > 0 ? $"{Ahead} por subir" : "al día");
}

public static class Remotes
{
    public static string Key(string repo, string remote) => repo + "|" + remote;

    /// <summary>Los remotos con su dirección, el principal primero: el que sigue la rama; si no, «origin».</summary>
    public static async Task<List<(string Name, string Url)>> ListAsync(GitRunner git, string repo, CancellationToken ct = default)
    {
        var names = (await git.RunAsync(repo, new[] { "remote" }, ct)).Lines.ToList();
        if (names.Count > 1)
        {
            var branch = (await git.RunAsync(repo, new[] { "symbolic-ref", "--quiet", "--short", "HEAD" }, ct)).Text;
            var followed = branch.Length == 0 ? "" : (await git.RunAsync(repo, new[] { "config", "--get", $"branch.{branch}.remote" }, ct)).Text;
            var primary = names.Contains(followed) ? followed : names.Contains("origin") ? "origin" : names[0];
            names.Remove(primary);
            names.Insert(0, primary);
        }
        var list = new List<(string, string)>();
        foreach (var name in names)
            list.Add((name, (await git.RunAsync(repo, new[] { "remote", "get-url", name }, ct)).Text));
        return list;
    }

    /// <summary>El servidor de cada remoto, con una sola llamada a git.</summary>
    public static async Task<Dictionary<string, string>> ServersAsync(GitRunner git, string repo, CancellationToken ct = default)
    {
        var servers = new Dictionary<string, string>();
        // Cada línea: «nombre<tab>dirección (fetch)».
        foreach (var line in (await git.RunAsync(repo, new[] { "remote", "-v" }, ct)).Lines)
        {
            var tab = line.IndexOf('\t');
            var end = line.LastIndexOf(" (fetch)", StringComparison.Ordinal);
            if (tab > 0 && end > tab) servers[line[..tab]] = RemoteUrl.Server(line[(tab + 1)..end]);
        }
        return servers;
    }

    /// <summary>El estado de cada remoto, o una lista vacía si hay menos de dos. Con <paramref name="fetch"/> consulta los secundarios.</summary>
    public static async Task<List<RemoteState>> StatesAsync(GitRunner git, AppSettings settings, string repo, bool fetch, CancellationToken ct = default)
    {
        var states = new List<RemoteState>();
        var remotes = await ListAsync(git, repo, ct);
        if (remotes.Count < 2) return states;
        var branch = (await git.RunAsync(repo, new[] { "symbolic-ref", "--quiet", "--short", "HEAD" }, ct)).Text;
        if (branch.Length == 0 || !(await git.RunAsync(repo, new[] { "rev-parse", "--verify", "--quiet", "HEAD" }, ct)).Ok) return states;
        var merge = (await git.RunAsync(repo, new[] { "config", "--get", $"branch.{branch}.merge" }, ct)).Text;

        foreach (var (name, url) in remotes)
        {
            var state = new RemoteState { Name = name, Url = url, Primary = states.Count == 0 };
            // Del principal ya se ocupa la comprobación normal.
            if (fetch && !state.Primary) state.Unreachable = !(await git.RunAsync(repo, new[] { "fetch", "--prune", name }, ct)).Ok;

            var target = state.Primary && merge.Length > 0 ? merge.Replace("refs/heads/", "") : branch;
            var counts = await git.RunAsync(repo, new[] { "rev-list", "--left-right", "--count", $"HEAD...refs/remotes/{name}/{target}" }, ct);
            var parts = counts.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (counts.Ok && parts.Length == 2 && int.TryParse(parts[0], out var ahead) && int.TryParse(parts[1], out var behind))
                (state.Published, state.Ahead, state.Behind) = (true, ahead, behind);
            state.Included = settings.PushRemotes.TryGetValue(Key(repo, name), out var chosen) ? chosen : state.Primary || state.Published;
            states.Add(state);
        }
        return states;
    }

    /// <summary>Los commits que le faltan a un remoto («hash mensaje (autor)»).</summary>
    public static async Task<List<string>> CommitsForAsync(GitRunner git, string repo, string remote, string branch, CancellationToken ct = default) =>
        (await git.RunAsync(repo, new[] { "log", "--format=%h %s (%an)", "-n", "100", $"refs/remotes/{remote}/{branch}..HEAD" }, ct)) is { Ok: true } r
            ? r.Lines.ToList() : new List<string>();
}
