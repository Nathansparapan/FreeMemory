using FreeMemory.Core;

internal static class OptimizationScheduleRegression
{
    private const ulong MiB = 1024 * 1024;

    private sealed class ManualClock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(ticks);
        public void Advance(int seconds) => ticks += TimeSpan.FromSeconds(seconds).Ticks;
    }

    private static MemorySample Pressure(ManualClock clock) => new(clock.GetUtcNow(),
        16384 * MiB, 256 * MiB, 16000 * MiB, 24000 * MiB, 10, 10, 2048 * MiB, 64 * MiB, 0, true);

    private static void Expect(bool condition, string description)
    {
        if (!condition) throw new Exception(description);
    }

    private static bool Advance(OptimizationSchedule schedule, ManualClock clock, int seconds,
        Func<MemorySample?> sample)
    {
        bool attempt = false;
        for (int elapsed = 0; elapsed < seconds; elapsed++)
        {
            clock.Advance(1);
            schedule.Observe(sample());
            attempt |= schedule.TryBeginAutomatic();
        }
        return attempt;
    }

    public static void Run()
    {
        var clock = new ManualClock();
        var schedule = new OptimizationSchedule(clock);
        int simulatedCleanups = 0;
        OptimizationResult SimulateCleanup()
        {
            simulatedCleanups++;
            var measurements = new Queue<CacheReading>([new(2048 * MiB, 256 * MiB), new(1024 * MiB, 1024 * MiB)]);
            return CacheOptimization.Run(() => measurements.Dequeue(), () => new(CacheCommandState.Completed));
        }

        Expect(!Advance(schedule, clock, 120, () => Pressure(clock)), "Automático iniciou sem consentimento.");
        schedule.SetEnabled(true);
        Expect(!Advance(schedule, clock, 60, () => Pressure(clock) with { LowMemory = false, Available = 4096 * MiB }),
            "Cache alto sem pressão não pode iniciar limpeza.");
        Expect(!Advance(schedule, clock, 60, () => Pressure(clock) with { FileCacheResident = 128 * MiB }),
            "Pouco cache residente não pode iniciar limpeza.");
        Console.WriteLine("OK: automático desligado por padrão e cache saudável não dispara limpeza");

        Expect(!Advance(schedule, clock, 59, () => Pressure(clock)), "Tentativa antes da janela de 60 segundos.");
        Expect(Advance(schedule, clock, 1, () => Pressure(clock)), "Pressão sustentada com excesso de cache não foi reconhecida.");
        Expect(!schedule.TryBeginManual(), "Manual concorreu com automático.");
        schedule.Complete(true, SimulateCleanup());
        Expect(schedule.Enabled && simulatedCleanups == 1, "Resultado fictício válido não preservou o automático.");
        Console.WriteLine("OK: pressão sustentada e excesso permitem uma tentativa simulada a cada 60 segundos");

        Expect(!Advance(schedule, clock, 10, () => Pressure(clock)), "Intervalo mínimo ignorado.");
        Expect(schedule.TryBeginManual(), "Manual ficou bloqueado após conclusão.");
        Expect(!Advance(schedule, clock, 50, () => Pressure(clock)), "Automático concorreu com manual.");
        schedule.Complete(false, SimulateCleanup());
        Expect(!Advance(schedule, clock, 59, () => Pressure(clock)), "Intervalo manual/automático não respeitado.");
        Expect(Advance(schedule, clock, 1, () => Pressure(clock)), "Automático não retomou na próxima janela permitida.");
        schedule.SetEnabled(false);
        schedule.Complete(true, SimulateCleanup());
        Expect(!Advance(schedule, clock, 120, () => Pressure(clock)) && simulatedCleanups == 3,
            "Desativar o automático não interrompeu novas tentativas.");
        Console.WriteLine("OK: manual e automático serializados; desligar cancela novas tentativas");

        schedule.SetEnabled(true);
        Expect(!Advance(schedule, clock, 60, () => Pressure(clock) with { ModifiedPages = null }), "Telemetria incompleta aceita.");
        Expect(!Advance(schedule, clock, 60, () => Pressure(clock) with { ModifiedPages = 1800 * MiB }), "Cache sem margem conservadora aceito.");
        Expect(!Advance(schedule, clock, 60, () => Pressure(clock) with { FileCacheHardMinimum = 1700 * MiB }), "Limite mínimo de cache ignorado.");
        Expect(!Advance(schedule, clock, 60, () => Pressure(clock) with { Time = clock.GetUtcNow().AddSeconds(-10) }), "Amostra antiga utilizada.");
        Expect(!Advance(schedule, clock, 20, () => Pressure(clock)), "Pressão curta acionou limpeza.");
        clock.Advance(20);
        schedule.Observe(Pressure(clock));
        Expect(!Advance(schedule, clock, 20, () => Pressure(clock)), "Lacuna de coleta simulou pressão sustentada.");
        Console.WriteLine("OK: falhas de telemetria, limites de cache, dados antigos e lacunas impedem a tentativa");

        foreach (var state in new[] { OptimizationState.AuthorizationUnavailable, OptimizationState.PermissionDenied,
            OptimizationState.Failed, OptimizationState.NoReduction, OptimizationState.Unverified })
        {
            schedule.SetEnabled(false);
            schedule.SetEnabled(true);
            Expect(Advance(schedule, clock, 60, () => Pressure(clock)), "Teste não criou tentativa automática.");
            schedule.Complete(true, new(state));
            Expect(!schedule.Enabled && !Advance(schedule, clock, 120, () => Pressure(clock)), $"Automático insistiu após {state}.");
        }
        schedule.SetEnabled(true);
        Expect(Advance(schedule, clock, 60, () => Pressure(clock)), "Tentativa para validar cooldown ausente.");
        schedule.Complete(true, new(OptimizationState.RateLimited));
        Expect(schedule.Enabled && !Advance(schedule, clock, 59, () => Pressure(clock)), "Rate limit do serviço ignorado.");
        Expect(Advance(schedule, clock, 1, () => Pressure(clock)), "Não retomou após intervalo do serviço.");
        schedule.Stop();
        schedule.Complete(true, new(OptimizationState.Reduced));
        schedule.SetEnabled(true);
        Expect(!schedule.Enabled && !schedule.TryBeginManual() && !Advance(schedule, clock, 120, () => Pressure(clock)),
            "Encerrar não bloqueou novos ciclos.");
        Console.WriteLine("OK: falhas pausam automático, cooldown do serviço e encerramento bloqueiam novas solicitações");
    }
}
