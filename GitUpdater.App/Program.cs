namespace GitUpdater.App;

internal static class Program
{
    private const string MutexName = @"Local\GitUpdater.SingleInstance";
    private const string ShowEventName = @"Local\GitUpdater.ShowWindow";

    private const string ExitEventName = @"Local\GitUpdater.Exit"; // lo activa el instalador para actualizar

    /// <param name="args">--background: arranca directamente en la bandeja, sin abrir la ventana.</param>
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out var isFirst);
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        using var exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);

        var restarted = args.Contains("--restart");
        if (!isFirst && restarted)
        {
            // La anterior se está cerrando para cambiar de tema: se espera a que suelte el testigo.
            try { isFirst = mutex.WaitOne(TimeSpan.FromSeconds(20)); }
            catch (AbandonedMutexException) { isFirst = true; }
        }

        if (!isFirst)
        {
            // Ya hay una abierta: se le pide que muestre su ventana y se sale.
            showEvent.Set();
            return;
        }

        var saved = GitUpdater.Core.SettingsStore.Load();
        GitUpdater.Core.ActivityLog.KeepDays = saved.LogKeepDays;
        GitUpdater.Core.ActivityLog.MaxTotalBytes = (long)saved.LogMaxMB << 20;
        GitUpdater.Core.ActivityLog.EnableFile(GitUpdater.Core.AppPaths.LogsDir);
        ApplicationConfiguration.Initialize();
        Theming.Init(saved.Theme);
        // Para que los avisos de progreso lleguen al hilo de la interfaz aunque aún no exista ninguna ventana.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        var background = args.Contains("--background", StringComparer.OrdinalIgnoreCase);
        using var context = new TrayContext(background, restarted);

        var ui = SynchronizationContext.Current!;
        var waiter = new Thread(() =>
        {
            var events = new WaitHandle[] { showEvent, exitEvent };
            while (WaitHandle.WaitAny(events) == 0) ui.Post(_ => context.ShowWindow(), null);
            ui.Post(_ => context.RequestExit(), null);
        }) { IsBackground = true };
        waiter.Start();

        Application.Run(context);
    }
}
