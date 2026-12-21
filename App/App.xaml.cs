using System.Globalization;
using System.Windows;

namespace FreeMemory;

internal enum SimulationScenario { None, Success, Zero, Permission, Approved, Denied, Cancelled, Failed }

public partial class App : Application
{
    internal SimulationScenario Simulation { get; private set; }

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
                _ => SimulationScenario.Permission
            };
        base.OnStartup(e);
    }
}
