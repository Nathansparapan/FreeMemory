using FreeMemory.Core;

var sampleTime = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
var start = sampleTime.UtcDateTime.AddMinutes(-5);
var old = new Snapshot(sampleTime.AddSeconds(-30), null,
    new[] { new ProcessReading(1, start, "ativo", 100), new ProcessReading(2, start, "antigo", 100) });
var latest = new Snapshot(sampleTime, null,
    new[] { new ProcessReading(1, start, "ativo", 400), new ProcessReading(2, start.AddMinutes(1), "novo", 900) });
var ranked = ProcessHistory.Rank(latest, new[] { old, latest });
if (ranked[0].Growth != 300 || ranked[0].Seconds != 30 || ranked[1].Growth != null)
    throw new Exception("Histórico de processos: PID reutilizado ou crescimento incorreto.");
Console.WriteLine("OK: crescimento por identidade do processo e intervalo real");
if (ProcessHistory.Rank(latest, new[] { old with { Time = sampleTime.AddSeconds(-61) } }).Any(p => p.Growth != null))
    throw new Exception("Histórico de processos: leitura antiga utilizada.");
Console.WriteLine("OK: janela de crescimento limitada");

void ExpectOptimization(string name, OptimizationState expected, CacheCommandState command,
    CacheReading? before, CacheReading? after, int expectedCalls, ulong reduction = 0)
{
    var readings = new Queue<CacheReading?>(new[] { before, after });
    int calls = 0;
    int readCalls = 0;
    var result = CacheOptimization.Run(() =>
    {
        readCalls++;
        return readings.Dequeue();
    }, () =>
    {
        calls++;
        return new(command, "resultado simulado");
    });
    if (result.State != expected || calls != expectedCalls || result.ReducedBytes != reduction)
        throw new Exception($"{name}: estado {result.State}, {calls} chamadas, {result.ReducedBytes} bytes.");
    int expectedReads = before is not null && command == CacheCommandState.Completed ? 2 : 1;
    if (readCalls != expectedReads)
        throw new Exception($"{name}: número incorreto de leituras ({readCalls}).");
    if (result.After is not null && (result.Before != before || result.After != after))
        throw new Exception($"{name}: leituras originais não preservadas.");
    Console.WriteLine($"OK: {name}");
}

ExpectOptimization("cache reduzido com RAM disponível diminuindo", OptimizationState.Reduced,
    CacheCommandState.Completed, new(800, 2000), new(500, 1800), 1, 300);
ExpectOptimization("cache intacto mesmo com RAM disponível aumentando", OptimizationState.NoReduction,
    CacheCommandState.Completed, new(800, 1000), new(800, 2000), 1);
ExpectOptimization("cache aumentou após chamada bem-sucedida", OptimizationState.NoReduction,
    CacheCommandState.Completed, new(800, 2000), new(900, 2000), 1);
ExpectOptimization("nenhum cache residente", OptimizationState.NoReduction,
    CacheCommandState.Completed, new(0, 2000), new(0, 2000), 1);
ExpectOptimization("comando sem permissão", OptimizationState.PermissionDenied,
    CacheCommandState.PermissionDenied, new(800, 2000), new(100, 3000), 1);
ExpectOptimization("comando não suportado", OptimizationState.Unavailable,
    CacheCommandState.Unavailable, new(800, 2000), new(100, 3000), 1);
ExpectOptimization("falha do Windows", OptimizationState.Failed,
    CacheCommandState.Failed, new(800, 2000), new(100, 3000), 1);
ExpectOptimization("leitura inicial ausente impede operação sem medição", OptimizationState.Unavailable,
    CacheCommandState.Completed, null, new(100, 3000), 0);
ExpectOptimization("chamada concluída sem leitura posterior", OptimizationState.Unverified,
    CacheCommandState.Completed, new(800, 2000), null, 1);

foreach (var (failure, expected) in new[]
{
    (AuthorizationFailure.Denied, OptimizationState.AuthorizationDenied),
    (AuthorizationFailure.Cancelled, OptimizationState.AuthorizationCancelled),
    (AuthorizationFailure.Unavailable, OptimizationState.AuthorizationUnavailable)
})
{
    var result = CacheOptimization.AuthorizationNotGranted(failure);
    if (result.State != expected || result.ReducedBytes != 0 || result.Before != null || result.After != null)
        throw new Exception($"Autorização {failure}: resultado inválido.");
    Console.WriteLine($"OK: autorização {failure} sem liberação de memória");
}
if (!CleanupProtocol.IsCleanupRequest("FMC1"u8, true) ||
    CleanupProtocol.IsCleanupRequest("FMC1x"u8, true) ||
    CleanupProtocol.IsCleanupRequest("FMC1"u8, false) ||
    CleanupProtocol.IsCleanupRequest("FMC2"u8, true))
    throw new Exception("Protocolo aceitou uma mensagem inválida.");
Console.WriteLine("OK: protocolo fixo, rejeição de parâmetros e versões desconhecidas");

if (!CleanupProtocol.MayAttempt(null, sampleTime) ||
    CleanupProtocol.MayAttempt(sampleTime, sampleTime.AddSeconds(59)) ||
    CleanupProtocol.MayAttempt(sampleTime.AddSeconds(60), sampleTime) ||
    !CleanupProtocol.MayAttempt(sampleTime, sampleTime.AddSeconds(60)))
    throw new Exception("Limitação de frequência incorreta.");
Console.WriteLine("OK: intervalo global de 60 segundos e relógio retrocedido");

var measured = new OptimizationResult(OptimizationState.Reduced, new(500, 1000), new(200, 900));
if (CleanupProtocol.Decode(CleanupProtocol.Encode(measured)) != measured)
    throw new Exception("Resposta alterou a medição.");
Console.WriteLine("OK: resposta preserva medidas separadas de cache e RAM");
try
{
    CleanupProtocol.Decode(CleanupProtocol.Encode(new(OptimizationState.Reduced)));
    throw new Exception("Resposta sem medição aceita como redução.");
}
catch (InvalidDataException) { Console.WriteLine("OK: rejeição de redução sem medições"); }
var limited = new OptimizationResult(OptimizationState.RateLimited, Detail: "Aguarde.");
if (CleanupProtocol.Decode(CleanupProtocol.Encode(limited)) != limited || limited.ReducedBytes != 0)
    throw new Exception("Resposta de limite inválida.");
Console.WriteLine("OK: limite de frequência reportado sem alegar liberação");
try
{
    CleanupProtocol.Decode(new byte[CleanupProtocol.MaximumReply + 1]);
    throw new Exception("Resposta excessiva aceita.");
}
catch (InvalidDataException) { Console.WriteLine("OK: rejeição de resposta acima do limite"); }
if (OperatingSystem.IsWindows())
    await WindowsPipeRegression.Run();
OptimizationScheduleRegression.Run();
Console.WriteLine("Todos os testes passaram.");
