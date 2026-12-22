using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FreeMemory.Core;
using Forms = System.Windows.Forms;

namespace FreeMemory;

public partial class MainWindow : Window
{
    private readonly WindowsSampler sampler = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly OptimizationSchedule optimizationSchedule = new(TimeProvider.System);
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? automaticCancellation;
    private readonly Forms.NotifyIcon trayIcon;
    private readonly Forms.ContextMenuStrip trayMenu;
    private readonly System.Drawing.Icon trayImage;
    private readonly List<Snapshot> history = new();
    private IReadOnlyList<ProcessRow> topProcesses = Array.Empty<ProcessRow>();
    private bool sampling, closing, started;
    private readonly bool simulation;
    private readonly SimulationScenario scenario;
    private const double CompactWidth = 460, CompactHeight = 650;

    public MainWindow()
    {
        InitializeComponent();
        scenario = ((App)Application.Current).Simulation;
        simulation = scenario != SimulationScenario.None;
        SimulationLabel.Visibility = simulation ? Visibility.Visible : Visibility.Collapsed;
        if (scenario == SimulationScenario.Pressure)
            SimulationLabel.Text = "Modo de simulação · pressão e limpeza fictícias";
        AutoOptimizationCheckBox.Checked += AutoOptimizationChanged;
        AutoOptimizationCheckBox.Unchecked += AutoOptimizationChanged;

        using (var stream = Application.GetResourceStream(new Uri("Assets/FreeMemory.ico", UriKind.Relative)).Stream)
        using (var image = new System.Drawing.Icon(stream))
            trayImage = (System.Drawing.Icon)image.Clone();
        trayMenu = new Forms.ContextMenuStrip();
        trayMenu.Items.Add("Restaurar", null, (_, _) => Dispatcher.InvokeAsync(RestoreFromTray));
        trayMenu.Items.Add("Sair", null, (_, _) => Dispatcher.InvokeAsync(Close));
        trayIcon = new Forms.NotifyIcon { Icon = trayImage, Text = "FreeMemory · Monitoramento ativo", ContextMenuStrip = trayMenu };
        trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left) Dispatcher.InvokeAsync(RestoreFromTray);
        };
        StateChanged += (_, _) =>
        {
            if (!closing && WindowState == WindowState.Minimized)
            {
                trayIcon.Visible = true;
                Hide();
            }
        };
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape && AdvancedView.Visibility == Visibility.Visible)
            {
                ShowCompact();
                args.Handled = true;
            }
        };
        timer.Tick += (_, _) => Capture();
        Loaded += (_, _) =>
        {
            StartMonitoring();
            AdvancedButton.Focus();
        };
        Closed += (_, _) =>
        {
            closing = true;
            timer.Stop();
            optimizationSchedule.Stop();
            lifetime.Cancel();
            lifetime.Dispose();
            trayIcon.Visible = false;
            trayIcon.Dispose();
            trayMenu.Dispose();
            trayImage.Dispose();
            if (!sampling) sampler.Dispose();
        };
    }

    private void StartMonitoring()
    {
        if (started || closing) return;
        started = true;
        FitWindow(CompactWidth, CompactHeight);
        Capture();
        timer.Start();
    }

    internal void StartInTray()
    {
        // Create the underlying window handle without showing a window or taking focus.
        new WindowInteropHelper(this).EnsureHandle();
        StartMonitoring();
        trayIcon.Visible = true;
    }

    internal void RestoreFromTray()
    {
        if (closing) return;
        WindowState = WindowState.Normal;
        Show();
        Activate();
        trayIcon.Visible = false;
    }

    private async void Capture()
    {
        if (sampling || closing) return;
        sampling = true;
        try
        {
            var snapshot = await Task.Run(sampler.Capture);
            if (closing) return;
            if (scenario == SimulationScenario.Pressure)
                snapshot = snapshot with { Memory = SimulatedPressure(snapshot.Time) };
            optimizationSchedule.Observe(snapshot.Memory);
            history.Add(snapshot);
            history.RemoveAll(s => snapshot.Time - s.Time > TimeSpan.FromSeconds(60));
            while (history.Count > 40) history.RemoveAt(0);
            RenderSnapshot(snapshot);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (closing) return;
            optimizationSchedule.Observe(null);
            StatusText.Text = "Falha temporária na coleta. Nova tentativa em instantes.";
            ClearCompact();
            RamHistory.Data = CommitHistory.Data = null;
            RamText.Text = CommitText.Text = "Indisponível";
            AvailableText.Text = "Disponível: —";
            CommitPercentText.Text = "Do limite atual: —";
            PagesText.Text = "— / —";
            RamBar.Value = CommitBar.Value = 0;
            PrivateGrid.ItemsSource = GrowthGrid.ItemsSource = null;
            topProcesses = Array.Empty<ProcessRow>();
            RenderSuggestions();
        }
        finally
        {
            sampling = false;
            if (closing) sampler.Dispose();
            else if (optimizationSchedule.TryBeginAutomatic()) _ = RunOptimization(true);
        }
    }

    private void RenderSnapshot(Snapshot snapshot)
    {
        if (snapshot.Memory is { IsValid: true } memory)
        {
            CompactPercent.Text = (1 - memory.AvailableRatio).ToString("P0");
            CompactRamBar.Value = (1 - memory.AvailableRatio) * 100;
            CompactTotal.Text = $"{GiB(memory.Total)} GiB";
            CompactUsed.Text = $"{GiB(memory.Total - memory.Available)} GiB";
            CompactAvailable.Text = $"{GiB(memory.Available)} GiB";
            CompactStatus.Text = $"Atualizado {snapshot.Time:HH:mm:ss}";
            RamText.Text = $"{GiB(memory.Total - memory.Available)} / {GiB(memory.Total)} GiB";
            RamBar.Value = (1 - memory.AvailableRatio) * 100;
            AvailableText.Text = $"Disponível: {GiB(memory.Available)} GiB";
            CommitText.Text = $"{GiB(memory.Committed)} / {GiB(memory.CommitLimit)} GiB";
            CommitBar.Value = Math.Clamp(memory.CommitRatio * 100, 0, 100);
            CommitPercentText.Text = $"Do limite atual: {memory.CommitRatio:P0}";
            PagesText.Text = $"{Rate(memory.PagesIn)} / {Rate(memory.PagesOut)}";
        }
        else
        {
            ClearCompact();
            RamText.Text = CommitText.Text = "Indisponível";
            RamBar.Value = CommitBar.Value = 0;
            AvailableText.Text = "Disponível: —";
            CommitPercentText.Text = "Do limite atual: —";
            PagesText.Text = "— / —";
        }
        RamHistory.Data = BuildHistoryGraph(snapshot.Time, s => 1 - s.AvailableRatio);
        CommitHistory.Data = BuildHistoryGraph(snapshot.Time, s => s.CommitRatio);
        var rows = ProcessHistory.Rank(snapshot, history);
        var ranked = rows.OrderByDescending(p => p.PrivateBytes).Take(20).ToArray();
        PrivateGrid.ItemsSource = ranked.Select(ToDisplay).ToArray();
        topProcesses = ranked.Take(3).ToArray();
        RenderSuggestions();
        GrowthGrid.ItemsSource = rows.Where(p => p.Growth > 0).OrderByDescending(p => p.Growth)
            .Take(20).Select(ToDisplay).ToArray();
        StatusText.Text = $"Última coleta {snapshot.Time:HH:mm:ss} · {rows.Count} processos acessíveis";
    }

    private void ClearCompact()
    {
        CompactPercent.Text = CompactTotal.Text = CompactUsed.Text = CompactAvailable.Text = "—";
        CompactRamBar.Value = 0;
        CompactStatus.Text = "Leitura indisponível";
    }

    private StreamGeometry BuildHistoryGraph(DateTimeOffset latest, Func<MemorySample, double> ratio)
    {
        var geometry = new StreamGeometry();
        using (var drawing = geometry.Open())
        {
            DateTimeOffset? previous = null;
            foreach (var snapshot in history)
            {
                double age = (latest - snapshot.Time).TotalSeconds;
                if (snapshot.Memory is not { IsValid: true } memory || age < 0 || age > 60)
                {
                    previous = null;
                    continue;
                }
                var point = new Point((60 - age) * 5, 50 - Math.Clamp(ratio(memory), 0, 1) * 48);
                if (previous is null || snapshot.Time - previous.Value > TimeSpan.FromSeconds(5))
                    drawing.BeginFigure(point, false, false);
                else
                    drawing.LineTo(point, true, false);
                previous = snapshot.Time;
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private void Advanced_Click(object sender, RoutedEventArgs e)
    {
        CompactView.Visibility = Visibility.Collapsed;
        AdvancedView.Visibility = Visibility.Visible;
        AdvancedScroll.ScrollToTop();
        BackButton.Focus();
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ShowCompact();

    private void ShowCompact()
    {
        AdvancedView.Visibility = Visibility.Collapsed;
        CompactView.Visibility = Visibility.Visible;
        AdvancedButton.Focus();
    }

    private void FitWindow(double desiredWidth, double desiredHeight)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        var monitor = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            int workWidth = info.Work.Right - info.Work.Left;
            int workHeight = info.Work.Bottom - info.Work.Top;
            Width = Math.Min(desiredWidth, workWidth / dpi.DpiScaleX);
            Height = Math.Min(desiredHeight, workHeight / dpi.DpiScaleY);
            int width = (int)Math.Round(Width * dpi.DpiScaleX);
            int height = (int)Math.Round(Height * dpi.DpiScaleY);
            SetWindowPos(hwnd, IntPtr.Zero, info.Work.Left + (workWidth - width) / 2,
                info.Work.Top + (workHeight - height) / 2, width, height, 0x0004 | 0x0010);
        }
        else
        {
            Rect work = SystemParameters.WorkArea;
            Width = Math.Min(desiredWidth, work.Width);
            Height = Math.Min(desiredHeight, work.Height);
            Left = work.Left + (work.Width - Width) / 2;
            Top = work.Top + (work.Height - Height) / 2;
        }
    }

    private void AutoOptimizationChanged(object sender, RoutedEventArgs e)
    {
        if (closing) return;
        bool enabled = AutoOptimizationCheckBox.IsChecked == true;
        optimizationSchedule.SetEnabled(enabled);
        if (!enabled) automaticCancellation?.Cancel();
        AutoStatusText.Text = enabled
            ? "Ativa · verifica pressão e cache a cada 60 s."
            : "Desligada · verificação a cada 60 s quando ativa.";
    }

    private async void Optimize_Click(object sender, RoutedEventArgs e)
    {
        if (!closing && optimizationSchedule.TryBeginManual()) await RunOptimization(false);
    }

    private async Task RunOptimization(bool automatic)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        if (automatic) automaticCancellation = cancellation;
        OptimizeButton.IsEnabled = false;
        AuthorizationPanel.Visibility = SuggestionsPanel.Visibility = Visibility.Collapsed;
        OptimizationTitle.Text = automatic ? "Otimização automática em andamento..."
            : simulation ? "Simulando limpeza..." : "Solicitando limpeza...";
        OptimizationDetails.Text = "Aguardando o resultado da operação.";
        OptimizationTitle.Foreground = new SolidColorBrush(Color.FromRgb(155, 183, 255));
        OptimizationResult result = new(OptimizationState.Unavailable, Detail: "A solicitação ficou indisponível.");
        try
        {
            result = await Task.Run(() =>
            {
                cancellation.Token.ThrowIfCancellationRequested();
                return simulation ? SimulateInitial() : OptimizeReal(automatic, cancellation.Token);
            });
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or System.ComponentModel.Win32Exception)
        {
            result = new(OptimizationState.Unavailable, Detail: "A API de limpeza do Windows está indisponível.");
        }
        catch (OperationCanceledException) { result = new(OptimizationState.Unavailable, Detail: "Solicitação cancelada."); }
        finally
        {
            if (automatic) automaticCancellation = null;
            optimizationSchedule.Complete(automatic, result);
            if (!closing)
            {
                OptimizeButton.IsEnabled = true;
                RenderOptimization(result, automatic);
                if (automatic && !optimizationSchedule.Enabled && AutoOptimizationCheckBox.IsChecked == true)
                {
                    AutoOptimizationCheckBox.IsChecked = false;
                    AutoStatusText.Text = "Pausada · confira o resultado e reative se necessário.";
                }
            }
        }
    }

    private static OptimizationResult OptimizeReal(bool automatic, CancellationToken cancellation)
    {
        if (automatic)
        {
            // Automatic requests only use the explicitly authorized installed component.
            return InstalledCacheClient.TryOptimize(cancellation,
                () => OptimizationSchedule.HasPressureAndExcessCache(WindowsSampler.ReadAutomaticMemory())) ??
                new(OptimizationState.AuthorizationUnavailable, Detail: "Componente autorizado de limpeza indisponível.");
        }
        var installed = InstalledCacheClient.TryOptimize(cancellation);
        cancellation.ThrowIfCancellationRequested();
        return installed ?? WindowsCacheOptimizer.Optimize();
    }

    private static MemorySample SimulatedPressure(DateTimeOffset time)
    {
        const ulong MiB = 1024 * 1024;
        return new(time, 16384 * MiB, 256 * MiB, 16000 * MiB, 24000 * MiB, 10, 10,
            2048 * MiB, 64 * MiB, 0, true);
    }

    private OptimizationResult SimulateInitial() => scenario switch
    {
        SimulationScenario.Success or SimulationScenario.Approved => SimulateOptimization(false),
        SimulationScenario.Pressure => SimulateOptimization(false, pressure: true),
        SimulationScenario.Zero => SimulateOptimization(true),
        SimulationScenario.Denied => CacheOptimization.AuthorizationNotGranted(AuthorizationFailure.Denied),
        SimulationScenario.Cancelled => CacheOptimization.AuthorizationNotGranted(AuthorizationFailure.Cancelled),
        SimulationScenario.Failed => new(OptimizationState.Failed, Detail: "O Windows recusou a operação (resultado fictício)."),
        _ => new(OptimizationState.PermissionDenied, Detail: "O Windows exige permissão adicional para esta limpeza.")
    };

    private static OptimizationResult SimulateOptimization(bool zero, bool pressure = false)
    {
        const ulong MiB = 1024 * 1024;
        var samples = new Queue<CacheReading>(new[]
        {
            new CacheReading((pressure ? 2048UL : 300UL) * MiB, (pressure ? 256UL : 1600UL) * MiB),
            new CacheReading((pressure ? 1024UL : zero ? 300UL : 100UL) * MiB,
                (pressure ? 1024UL : 1650UL) * MiB)
        });
        return CacheOptimization.Run(() => samples.Dequeue(), () => new(CacheCommandState.Completed));
    }

    private void Authorize_Click(object sender, RoutedEventArgs e)
    {
        if (optimizationSchedule.Busy || closing) return;
        // The portable build does not have an administrator-installed, protected service.
        RenderOptimization(CacheOptimization.AuthorizationNotGranted(AuthorizationFailure.Unavailable));
    }

    private void RenderOptimization(OptimizationResult result, bool automatic = false)
    {
        var (title, color) = result.State switch
        {
            OptimizationState.Reduced => ("Limpeza concluída", "#74EAD4"),
            OptimizationState.NoReduction => ("Limpeza concluída · 0 bytes de redução", "#9BB7FF"),
            OptimizationState.Unverified => ("Limpeza sem medição posterior", "#FFCE81"),
            OptimizationState.PermissionDenied => ("Sem permissão do Windows", "#FFCE81"),
            OptimizationState.AuthorizationDenied => ("Autorização negada", "#FFCE81"),
            OptimizationState.AuthorizationCancelled => ("Autorização cancelada", "#FFCE81"),
            OptimizationState.AuthorizationUnavailable => ("Autorização indisponível nesta versão", "#FFCE81"),
            OptimizationState.RateLimited => ("Aguarde para otimizar novamente", "#9BB7FF"),
            OptimizationState.Unavailable => ("Limpeza indisponível", "#FFCE81"),
            _ => ("Falha na limpeza", "#FF9E9E")
        };
        if (automatic) title = $"Automática · {title}";
        OptimizationTitle.Text = simulation ? $"Simulação · {title}" : title;
        OptimizationTitle.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        bool notGranted = result.State is OptimizationState.PermissionDenied or OptimizationState.AuthorizationDenied
            or OptimizationState.AuthorizationCancelled or OptimizationState.AuthorizationUnavailable;
        AuthorizationPanel.Visibility = !automatic && result.State == OptimizationState.PermissionDenied ? Visibility.Visible : Visibility.Collapsed;
        AuthorizationHint.Text = "Na edição MSI, o administrador autoriza o componente opcional durante a instalação.";
        AuthorizeButton.Content = "_Sobre a autorização";
        SuggestionsPanel.Visibility = !automatic && (notGranted || result.State is OptimizationState.Unavailable or OptimizationState.Failed)
            ? Visibility.Visible : Visibility.Collapsed;
        RenderSuggestions();

        if (result.Before is { } before && result.After is { } after)
        {
            string change = result.ReducedBytes > 0
                ? $"Redução observada: {Amount(result.ReducedBytes)}."
                : after.ResidentBytes > before.ResidentBytes
                    ? $"Cache aumentou {Amount(after.ResidentBytes - before.ResidentBytes)}."
                    : "Cache permaneceu igual.";
            OptimizationDetails.Text = $"Cache de arquivos: {Amount(before.ResidentBytes)} → {Amount(after.ResidentBytes)}.\n{change}\n" +
                $"RAM disponível: {Amount(before.AvailableBytes)} → {Amount(after.AvailableBytes)}.\n" +
                "Leituras variam com a atividade do sistema.";
            if (!string.IsNullOrEmpty(result.Detail)) OptimizationDetails.Text += $"\n{result.Detail}";
        }
        else
        {
            var detail = result.Detail ?? "O resultado da operação ficou indisponível.";
            OptimizationDetails.Text = notGranted
                ? $"Nenhuma memória liberada (0 bytes). {detail}"
                : detail;
        }
        if (!automatic && CompactView.Visibility == Visibility.Visible && IsVisible)
            Dispatcher.BeginInvoke(() => FeedbackPanel.BringIntoView(), DispatcherPriority.Loaded);
    }

    private void RenderSuggestions()
    {
        if (SuggestionsPanel.Visibility != Visibility.Visible) return;
        SuggestionList.Text = topProcesses.Count == 0
            ? "Aguardando leitura dos processos acessíveis."
            : string.Join("\n", topProcesses.Select(p => $"{p.Name} (PID {p.Pid}) · {p.PrivateBytes / 1048576d:N1} MiB"));
    }

    private static string Amount(ulong bytes) => bytes >= 1048576
        ? $"{bytes / 1048576d:N1} MiB" : $"{bytes:N0} bytes";

    private static string GiB(ulong bytes) => (bytes / 1073741824d).ToString("N1");
    private static string Rate(double? rate) => rate?.ToString("N0") ?? "—";
    private static ProcessDisplay ToDisplay(ProcessRow p) => new(p.Name, p.Pid,
        (p.PrivateBytes / 1048576d).ToString("N1"),
        p.Growth is { } growth ? $"+{growth / 1048576d:N1}" : "—",
        p.Seconds is { } seconds ? $"{seconds:N0} s" : "—");

    private sealed record ProcessDisplay(string Name, int Pid, string PrivateMiB, string GrowthMiB, string Interval);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public NativeRect Monitor, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
