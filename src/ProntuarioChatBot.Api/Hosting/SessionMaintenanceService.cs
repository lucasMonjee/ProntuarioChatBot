using ProntuarioChatBot.Application.Sessions;

namespace ProntuarioChatBot.Api.Hosting;

/// <summary>Roda a manutenção das sessões de WhatsApp a cada 10 minutos (expira ociosas, apaga antigas).</summary>
public sealed class SessionMaintenanceService(IServiceScopeFactory scopes, ILogger<SessionMaintenanceService> log)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<SessionMaintenance>().RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                log.LogError(ex, "Falha na manutenção de sessões.");
            }
        }
    }
}
