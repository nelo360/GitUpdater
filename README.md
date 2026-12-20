# GitUpdater

**English** · [Español](README.es.md)

A Windows tray app that runs `git pull` on all your repositories, tells you which ones have commits waiting to be
pushed, and lets you push them, with a summary of everything that happened.

> The user interface is currently **in Spanish only**. Menu and button names below are shown as they appear in the app.

## Features

- **Update or just check** every repository found in the folders you choose, manually or on a schedule.
- **Safe by design:** it only fast-forwards. It never merges, rebases or stashes on its own, and never force-pushes.
- **Status at a glance:** colour-coded rows, commits to push and to pull, uncommitted changes, last pull and push.
- **Everyday git:** commit, history, branches and tags, stash, clone, create repositories, change the remote.
- **Explorer and editor** for each repository: edit files, review changes, commit (whole files or single hunks), push and search, without leaving the app (full version).
- **Merge by blocks** in the comparison: copy a change from one side to the other and save.
- **Compare** files and folders side by side, and view any diff in two columns (full version).
- **Stays out of the way:** tray icon, start with Windows, notifications, warning before shutting down with unpushed commits.
- **Themes:** light, dark, console, Nord, Solarized light, midnight, or follow Windows.

## Download and install

Get the files from [Releases](https://github.com/nelo360/GitUpdater/releases).

| File | Size | When to use it |
|---|---|---|
| `GitUpdater-Setup-x.y.z.exe` | ~48 MB | Installer. Installs for the current user, no administrator rights needed. |
| `GitUpdater.exe` | ~47 MB | Portable. Bundles .NET, runs on 64-bit Windows with nothing else to install. |
| `GitUpdater-Light.exe` | ~0.4 MB | Small launcher. If .NET 10 Desktop Runtime is missing, it offers to download it from Microsoft, verifies its signature and installs it. |

The **Light** version has no explorer or editor, comparator, actionable notifications, SSH key wizard or built-in updater.

The executables are not code-signed, so Windows SmartScreen may warn you.

**Requirements:** 64-bit Windows 10 (1809) or later, and [git](https://git-scm.com). If git is missing, the app offers to
download Git for Windows from its official GitHub page, checking the SHA-256 and digital signature first. It always asks
before downloading or installing anything.

## Getting started

1. Run the app.
2. Open **Herramientas > Ajustes** (Settings) and choose the folders that contain your repositories.
3. Press **Actualizar ahora** (pull) or **Comprobar** (check only, changes nothing).

Closing the window keeps the app in the tray; quit with **Salir** in the tray icon menu.
`GitUpdater.exe --background` starts straight in the tray.

## Repository states

| State | Meaning |
|---|---|
| Actualizado / Al día | Updated / already up to date |
| Por bajar | The server has commits you don't have yet (check only) |
| Por subir | You have commits that are not pushed |
| Divergente | Both local and remote commits; says whether they would merge cleanly |
| Conflicto | Merging would clash in some files, or there are unresolved conflicts |
| Error | Network, credentials, changes that would be overwritten, deleted remote branch… |
| Omitido | Skipped: no remote, no upstream branch, no commits or detached HEAD |

## What you can do

- **Right-click a repository:** check, pull, push, resolve, commit, history and README, branches and tags (create,
  clone, delete, merge with a conflict preview, compare, cherry-pick, clean up merged ones), stash, open folder,
  terminal, VS Code or web page. Double-click runs the action you choose in Settings.
- **Subir pendientes:** lists unpushed commits and pushes the repositories you tick.
- **Several remotes** (say GitLab and GitHub): each one's status is shown, and you can push to all of them at once.
  Pulling only uses the remote the branch tracks.
- **Repositorio:** create, clone, or explore a remote repository before cloning it.
- **Ver:** what's new across all repositories, live console of every git command, and saved logs.
- **Commits and tags:** double-click to open them, or hover to preview.
- **Herramientas > Comparar archivos o carpetas** (full version): side-by-side files and folder trees; `F8` and
  `Shift+F8` jump between differences. Read-only.

Press `F1` inside the app for the full help. Shortcuts: `Ctrl+F` search, `Ctrl+Ñ` console.

## Credentials and privacy

GitUpdater **never stores passwords or tokens**. HTTPS credentials are handed to `git credential`, which keeps them in
the Windows Credential Manager (Git Credential Manager). SSH uses your own keys. Secrets are masked in the logs.

Settings, history and logs live in `%AppData%\GitUpdater`.

Besides your own git servers, the app contacts github.com and builds.dotnet.microsoft.com once a day to look for new
versions of git and .NET (can be turned off in Settings), and the full version checks GitLab for new GitUpdater releases.

## Building from source

You need the .NET 10 SDK, and Inno Setup 6 to build the installer.

```powershell
dotnet run --project GitUpdater.Tests   # end-to-end tests with real git repositories in a temp folder
.\publicar.ps1                          # builds both executables and the installer into dist\
```

`publicar.ps1` asks for the version number (Enter keeps the current one). Close GitUpdater first if it is running from `dist`.

| Project | Contents |
|---|---|
| `GitUpdater.Core` | Repository scanning, update, push, comparison, accounts, installers, settings (no UI) |
| `GitUpdater.App` | Windows Forms window, tray, startup and scheduling |
| `GitUpdater.Launcher` | Launcher for the Light version (C# 5, compiled with the `csc.exe` shipped with Windows) |
| `GitUpdater.Tests` | End-to-end tests and window snapshots (`GitUpdater.Tests.dll ui <folder>`) |

Add your changes to `CHANGELOG.md` under `## Sin publicar`.

### Releasing (maintainer)

The built-in updater reads **GitLab** releases, so that project must stay public. GitHub releases are for downloads.

1. `.\publicar.ps1`, then commit.
2. Push to both: `git push origin main` and `git push github main`.
3. `.\subir-release.ps1` publishes to both (`-Simular` for a dry run, `-Solo github` for one). It asks for a GitLab
   token with `api` scope and a GitHub token with `Contents: Read and write`.

## License

[MIT](LICENSE) © 2026 nelo360

The built-in editor of the full version uses [Scintilla5.NET](https://github.com/desjarlais/Scintilla.NET) (MIT), with Scintilla and Lexilla by Neil Hodgson.
