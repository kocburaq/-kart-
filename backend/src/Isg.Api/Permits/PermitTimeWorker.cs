using Isg.Api.Data;
using Isg.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Permits;

/// <summary>
/// Kimse kartı açmasa da saatle gelen geçişleri uygular: başlangıçta aktifleşme, bitişte otomatik pasife düşme.
/// Aralık "Workflow:RefreshSeconds" ile ayarlanır; 0 kapatır (testler okuma anındaki yenilemeyle çalışır).
/// </summary>
public class PermitTimeWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<PermitTimeWorker> logger) : BackgroundService
{
    private static readonly PermitStatus[] Timed =
        [PermitStatus.Submitted, PermitStatus.TeamSigning, PermitStatus.SiteApproval, PermitStatus.Ready, PermitStatus.Active];

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var seconds = config.GetValue("Workflow:RefreshSeconds", 30);
        if (seconds <= 0) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        do
        {
            try
            {
                await RefreshAllAsync(ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "İzin süre kontrolü başarısız oldu.");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    public async Task<int> RefreshAllAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IsgDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<PermitService>();
        var wf = scope.ServiceProvider.GetRequiredService<WorkflowService>();

        var horizon = svc.Today.AddDays(1);
        var ids = await db.Permits.Where(p => Timed.Contains(p.Status) && p.WorkDate <= horizon).Select(p => p.Id).ToListAsync(ct);
        var changed = 0;
        foreach (var id in ids)
        {
            var p = await svc.LoadAsync(id);
            if (p is null || !wf.Refresh(p)) continue;
            try
            {
                await db.SaveChangesAsync(ct);
                changed++;
            }
            catch (DbUpdateConcurrencyException)
            {
                // Aynı anda biri kartı güncelledi; bir sonraki turda tekrar denenir.
                db.ChangeTracker.Clear();
            }
        }
        return changed;
    }
}
