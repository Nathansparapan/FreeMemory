namespace FreeMemory.Core;

public sealed record CacheReading(ulong ResidentBytes, ulong AvailableBytes);

public enum CacheCommandState { Completed, PermissionDenied, Unavailable, Failed }
public sealed record CacheCommandResult(CacheCommandState State, string? Detail = null);

public enum OptimizationState
{
    Reduced, NoReduction, Unverified, PermissionDenied, Unavailable, Failed,
    AuthorizationDenied, AuthorizationCancelled, AuthorizationUnavailable, RateLimited
}

public enum AuthorizationFailure { Denied, Cancelled, Unavailable }

public sealed record OptimizationResult(OptimizationState State, CacheReading? Before = null,
    CacheReading? After = null, string? Detail = null)
{
    public ulong ReducedBytes => Before != null && After != null && Before.ResidentBytes > After.ResidentBytes
        ? Before.ResidentBytes - After.ResidentBytes : 0;
}

public static class CacheOptimization
{
    public static OptimizationResult AuthorizationNotGranted(AuthorizationFailure failure) => failure switch
    {
        AuthorizationFailure.Denied => new(OptimizationState.AuthorizationDenied,
            Detail: "A autorização para esta limpeza foi negada."),
        AuthorizationFailure.Cancelled => new(OptimizationState.AuthorizationCancelled,
            Detail: "A autorização para esta limpeza foi cancelada."),
        AuthorizationFailure.Unavailable => new(OptimizationState.AuthorizationUnavailable,
            Detail: "A edição MSI configura a autorização do componente opcional durante a instalação administrativa. Nesta sessão, a autorização não está disponível."),
        _ => throw new ArgumentOutOfRangeException(nameof(failure))
    };

    public static OptimizationResult Run(Func<CacheReading?> measure, Func<CacheCommandResult> flush)
    {
        var before = measure();
        if (before is null)
            return new(OptimizationState.Unavailable, Detail: "Não foi possível medir o cache antes da ação. Nenhuma limpeza executada.");

        var command = flush();
        if (command.State != CacheCommandState.Completed)
            return FromFailure(command);

        var after = measure();
        if (after is null)
            return new(OptimizationState.Unverified, before,
                Detail: "O Windows concluiu a solicitação, mas a leitura posterior ficou indisponível.");

        var state = after.ResidentBytes < before.ResidentBytes
            ? OptimizationState.Reduced : OptimizationState.NoReduction;
        return new(state, before, after);
    }

    public static OptimizationResult FromFailure(CacheCommandResult command)
    {
        var state = command.State switch
        {
            CacheCommandState.PermissionDenied => OptimizationState.PermissionDenied,
            CacheCommandState.Unavailable => OptimizationState.Unavailable,
            CacheCommandState.Failed => OptimizationState.Failed,
            _ => throw new ArgumentException("O comando precisa ter falhado.", nameof(command))
        };
        return new(state, Detail: command.Detail);
    }
}
