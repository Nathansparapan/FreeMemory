using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using FreeMemory;
using FreeMemory.Core;
using Forms = System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new App();
        // Use the existing simulation scenario before constructing the application window.
        var simulation = typeof(App).GetProperty("Simulation", BindingFlags.Instance | BindingFlags.NonPublic)!;
        simulation.SetValue(app, Enum.Parse(simulation.PropertyType, "Pressure"));
        var window = new MainWindow();
        if (args.Contains("--sem-janela", StringComparer.OrdinalIgnoreCase))
            return VerifyHiddenTrayStartup(app, window);
        var timer = Field<DispatcherTimer>(window, "timer");
        var tray = Field<Forms.NotifyIcon>(window, "trayIcon");
        var menu = Field<Forms.ContextMenuStrip>(window, "trayMenu");
        var schedule = Field<OptimizationSchedule>(window, "optimizationSchedule");
        Exception? failure = null;
        bool tested = false, running = false;

        window.Loaded += async (_, _) =>
        {
            if (running) return;
            running = true;
            try
            {
                await Task.Delay(500);
                var toggle = Element<CheckBox>(window, "AutoOptimizationCheckBox");
                var title = Element<TextBlock>(window, "OptimizationTitle");
                var status = Element<TextBlock>(window, "CompactStatus");
                Expect(Element<TextBlock>(window, "SimulationLabel").Text.Contains("fictícias"), "Modo de simulação não confirmado.");
                Expect(toggle.IsChecked == false, "Automático iniciou ligado.");
                double width = window.Width, height = window.Height;
                IntPtr handle = new WindowInteropHelper(window).Handle;
                string firstReading = status.Text;
                toggle.IsChecked = true;
                window.WindowState = WindowState.Minimized;
                await Task.Delay(500);
                Expect(!window.IsVisible && tray.Visible && timer.IsEnabled && schedule.Enabled,
                    "Minimizar não preservou bandeja, agendamento e coleta.");
                Console.WriteLine("OK: janela oculta, ícone de bandeja visível e timers da mesma instância ativos");

                // Allow the real dispatcher timer to tick while the UI is hidden. All cleanup is fictional.
                var deadline = DateTimeOffset.UtcNow.AddSeconds(70);
                while (!title.Text.Contains("Automática · Limpeza concluída") && DateTimeOffset.UtcNow < deadline)
                    await Task.Delay(250);
                Expect(!window.IsVisible && title.Text.Contains("Simulação · Automática · Limpeza concluída") && status.Text != firstReading,
                    "O ciclo automático simulado não completou enquanto minimizado.");
                Console.WriteLine("OK: otimização automática fictícia concluiu em segundo plano após o intervalo real de 60 s");

                // Exercise the wired notification-icon context-menu event, independently of Explorer's layout.
                menu.Items[0].PerformClick();
                await Task.Delay(500);
                Expect(window.IsVisible && !tray.Visible && window.WindowState == WindowState.Normal &&
                    new WindowInteropHelper(window).Handle == handle && window.Width == width && window.Height == height,
                    "Restaurar não recuperou a mesma janela com a dimensão original.");
                toggle.IsChecked = false;
                Expect(!schedule.Enabled, "Desativação do automático falhou.");
                Element<Button>(window, "OptimizeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(500);
                Expect(title.Text == "Simulação · Limpeza concluída", "Otimização manual simulada não respondeu.");
                Element<Button>(window, "AdvancedButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Expect(window.Width == width && window.Height == height && !Element<Button>(window,"OptimizeButton").IsVisible,
                    "Tela avançada mudou dimensão ou expôs a limpeza.");
                Element<Button>(window, "BackButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.WindowState = WindowState.Minimized;
                await Task.Delay(500);
                Expect(!window.IsVisible && tray.Visible, "Segunda minimização falhou.");
                tested = true;
                menu.Items[1].PerformClick();
            }
            catch (Exception ex) { failure = ex; window.Close(); }
        };

        app.Run(window);
        if (failure is not null) throw new Exception("Falha no teste de UI.", failure);
        Expect(tested && !timer.IsEnabled && !schedule.Enabled && !tray.Visible,
            "Sair não encerrou a janela, o timer e o ícone.");
        Console.WriteLine("OK: Restaurar da bandeja, botão manual, Avançado, desativação e Sair (timer/ícone encerrados)");
        return 0;
    }

    private static int VerifyHiddenTrayStartup(App app, MainWindow window)
    {
        // Exercise the exact startup method and mutex using a unique test name.
        // No window is shown, no input is sent, and automatic optimization remains off.
        string testSid = "test-" + Guid.NewGuid().ToString("N");
        var acquire = typeof(App).GetMethod("AcquireInstance", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Expect((bool)acquire.Invoke(app, new object[] { testSid, true })!, "Primeira instância de teste não adquiriu o mutex.");
        Expect(!(bool)acquire.Invoke(app, new object[] { testSid, true })!, "Segunda instância não foi bloqueada.");
        var timer = Field<DispatcherTimer>(window, "timer");
        var tray = Field<Forms.NotifyIcon>(window, "trayIcon");
        var schedule = Field<OptimizationSchedule>(window, "optimizationSchedule");
        app.MainWindow = window;
        app.ShutdownMode = ShutdownMode.OnMainWindowClose;
        typeof(MainWindow).GetMethod("StartInTray", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
        Expect(!window.IsVisible && tray.Visible && timer.IsEnabled && !schedule.Enabled &&
            Element<CheckBox>(window, "AutoOptimizationCheckBox").IsChecked == false,
            "Inicialização direta na bandeja exibiu a janela ou habilitou limpeza automática.");
        app.Dispatcher.BeginInvoke(() => window.Close());
        app.Run();
        Expect(!timer.IsEnabled && !tray.Visible && !schedule.Enabled, "Encerrar após início oculto não liberou os recursos.");
        Console.WriteLine("OK: início direto na bandeja sem exibir janela, monitor ativo, limpeza automática desligada e encerramento");
        Console.WriteLine("OK: mutex de instância IPC isolado para teste bloqueia segundo lançamento");
        return 0;
    }

    private static T Field<T>(MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static T Element<T>(MainWindow window, string name) => (T)window.FindName(name);
    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
