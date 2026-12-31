using Endfield.Server.Assets;
using Endfield.Server.Network;
using Endfield.Server.Storage;

namespace Endfield.Server.Game.Systems;

/// <summary>
/// Background production ticker aligned with <c>FactoryMinerTable.msPerRound</c> (3000 ms).
/// Periodically drives <see cref="FactoryHandlers.TickProductionAsync"/> for online players
/// whose login full-sync has completed and who have active powered miners, machines, or
/// burn-power generators. Uses a short cancellable player-lock timeout so background ticks
/// never stall interactive packet handling.
/// </summary>
public sealed class FactoryProductionTicker : BackgroundService
{
    public static readonly TimeSpan DefaultTickInterval = TimeSpan.FromMilliseconds(3000);
    public static readonly TimeSpan DefaultLockAcquireTimeout = TimeSpan.FromMilliseconds(50);

    private readonly SessionRegistry _sessions;
    private readonly FactoryHandlers _factoryHandlers;
    private readonly ILogger<FactoryProductionTicker> _logger;
    private readonly TimeSpan _tickInterval;
    private readonly TimeSpan _lockAcquireTimeout;

    public FactoryProductionTicker(
        SessionRegistry sessions,
        FactoryHandlers factoryHandlers,
        ILogger<FactoryProductionTicker> logger)
        : this(sessions, factoryHandlers, logger, DefaultTickInterval, DefaultLockAcquireTimeout)
    {
    }

    internal FactoryProductionTicker(
        SessionRegistry sessions,
        FactoryHandlers factoryHandlers,
        ILogger<FactoryProductionTicker> logger,
        TimeSpan tickInterval,
        TimeSpan? lockAcquireTimeout = null)
    {
        _sessions = sessions;
        _factoryHandlers = factoryHandlers;
        _logger = logger;
        _tickInterval = tickInterval > TimeSpan.Zero ? tickInterval : DefaultTickInterval;
        _lockAcquireTimeout = lockAcquireTimeout is { Ticks: > 0 } t ? t : DefaultLockAcquireTimeout;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_tickInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await TickOnceAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    public async Task<int> TickOnceAsync(CancellationToken ct = default)
    {
        var sessions = _sessions.OnlineSessions;
        if (sessions.Count == 0)
            return 0;

        var totalCompleted = 0;

        foreach (var ctx in sessions)
        {
            if (ct.IsCancellationRequested)
                break;

            if (ctx is null || ctx.IsSuperseded || !ctx.IsFullSyncCompleted || !_sessions.IsCurrent(ctx))
                continue;

            try
            {
                using var lockTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                lockTimeoutCts.CancelAfter(_lockAcquireTimeout);

                var sessionCompleted = await _sessions.RunWithPlayerLockAsync(
                    ctx.Uid,
                    async () =>
                    {
                        if (ctx.IsSuperseded || !ctx.IsFullSyncCompleted || !_sessions.IsCurrent(ctx))
                            return 0;

                        var completedForSession = 0;
                        var chapters = ctx.Player.Factory.Chapters.ToList();
                        foreach (var (chapterId, chapter) in chapters)
                        {
                            if (ct.IsCancellationRequested || ctx.IsSuperseded)
                                break;

                            if (chapter is null || !HasActiveProductionWork(chapter))
                                continue;

                            completedForSession += await _factoryHandlers.TickProductionAsync(
                                ctx.Player,
                                ctx,
                                ctx.Assets,
                                chapterId,
                                rounds: 1,
                                ct);
                        }

                        return completedForSession;
                    },
                    lockTimeoutCts.Token);

                totalCompleted += sessionCompleted;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Player lock was busy with an interactive packet; skip this tick without stalling.
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Factory production tick skipped for UID '{Uid}' due to transient error.", ctx.Uid);
            }
        }

        return totalCompleted;
    }

    internal static bool HasActiveProductionWork(FactoryChapterState chapter)
    {
        if (chapter.Nodes is not { Count: > 0 })
            return false;

        var (_, _, isStopped) = LoginSyncService.ComputeChapterPower(chapter);
        if (isStopped)
            return false;

        foreach (var node in chapter.Nodes)
        {
            if (node.IsDeactive)
                continue;

            if (node.NodeType is 4 or 36 or 50)
                return true;

            if ((node.NodeType == 5 || AssetManager.IsStandardProducerMachineTemplate(node.TemplateId)) &&
                (!string.IsNullOrEmpty(node.FormulaId) || !string.IsNullOrEmpty(node.ProducerMode)))
            {
                return true;
            }

            if (!string.IsNullOrEmpty(node.FormulaId) || !string.IsNullOrEmpty(node.ProducerMode))
                return true;

            if (node.NodeType == 10 && node.BatteryBurn is { EnergyCurrent: > 0 })
                return true;
        }

        return false;
    }
}
