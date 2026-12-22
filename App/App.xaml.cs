using System.Globalization;
using System.Windows;
using System.Security.Principal;

namespace FreeMemory;

internal enum SimulationScenario { None, Success, Zero, Permission, Approved, Denied, Cancelled, Failed, Pressure }

public partial class App : Application
{
    internal SimulationScenario Simulation { get; private set; }
    private Mutex? instanceMutex;
    private EventWaitHandle? restoreEvent;
    private RegisteredWaitHandle? restoreWait;

    protected override void OnStartup(StartupEventArgs e)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("pt-BR");
        const string option = "--simular-otimizacao";
        var simulationArgument = e.Args.FirstOrDefault(a =>
            a.Equals(option, StringComparison.OrdinalIgnoreCase) ||
            a.StartsWith(option + "=", StringComparison.OrdinalIgnoreCase));
        if (simulationArgument != null)
            Simulation = simulationArgument[(option.Length)..].ToLowerInvariant() switch
            {
                "" or "=sucesso" => SimulationScenario.Success,
                "=zero" => SimulationScenario.Zero,
                "=autorizada" => SimulationScenario.Approved,
                "=negada" => SimulationScenario.Denied,
                "=cancelada" => SimulationScenario.Cancelled,
                "=falha" => SimulationScenario.Failed,
                "=pressao" => SimulationScenario.Pressure,
                _ => SimulationScenario.Permission
            };
        base.OnStartup(e);

        // A test may supply its own window via Application.Run(window).
        if (MainWindow is not null) return;
        bool startInTray = e.Args.Any(arg => arg.Equals("--pos-instalacao", StringComparison.OrdinalIgnoreCase));
        if (startInTray && !InteractiveLaunchToken.IsOrdinaryUser())
        {
            Shutdown();
            return;
        }

        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is not { } user || !AcquireInstance(user.Value, startInTray))
        {
            Shutdown();
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        if (startInTray) window.StartInTray();
        else window.Show();
    }

    private bool AcquireInstance(string sid, bool installerLaunch)
    {
        string name = $@"Local\FreeMemory.Monitor.{sid}";
        string signal = name + ".Restore";
        try
        {
            var mutex = new Mutex(true, name, out bool created);
            if (!created)
            {
                mutex.Dispose();
                if (!installerLaunch && EventWaitHandle.TryOpenExisting(signal, out var existing))
                {
                    using (existing) existing.Set();
                }
                return false;
            }
            instanceMutex = mutex;
            restoreEvent = new EventWaitHandle(false, EventResetMode.AutoReset, signal);
            restoreWait = ThreadPool.RegisterWaitForSingleObject(restoreEvent, (_, _) =>
            {
                if (!Dispatcher.HasShutdownStarted)
                    Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.RestoreFromTray());
            }, null, Timeout.Infinite, false);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or System.IO.IOException)
        {
            return false;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        restoreWait?.Unregister(null);
        restoreEvent?.Dispose();
        instanceMutex?.ReleaseMutex();
        instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
