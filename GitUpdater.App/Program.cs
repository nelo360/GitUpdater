namespace GitUpdater.App;

internal static class Program
{
    private const string MutexName = @"Local\GitUpdater.SingleInstance";
    private const string ShowEventName = @"Local\GitUpdater.ShowWindow";

    /// <param name="args">--background: arranca directamente en la bandeja, sin abrir la ventana.</param>
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out var isFirst);
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);

        if (!isFirst)
        {
            // Ya hay una abierta: se le pide que muestre su ventana y se sale.
            showEvent.Set();
            return;
        }

        GitUpdater.Core.ActivityLog.EnableFile(GitUpdater.Core.AppPaths.LogsDir);
        ApplicationConfiguration.Initialize();
        // Para que los avisos de progreso lleguen al hilo de la interfaz aunque aún no exista ninguna ventana.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        var background = args.Contains("--background", StringComparer.OrdinalIgnoreCase);
        using var context = new TrayContext(background);

        var ui = SynchronizationContext.Current!;
        var waiter = new Thread(() =>
        {
            while (showEvent.WaitOne()) ui.Post(_ => context.ShowWindow(), null);
        }) { IsBackground = true };
        waiter.Start();

        Application.Run(context);
    }
}
