using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EnsureThat;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OneBeyond.Studio.Application.SharedKernel.IntegrationEvents;
using OneBeyond.Studio.Domain.SharedKernel.Entities;

namespace OneBeyond.Studio.DataAccess.EFCore.IntegrationEvents;

internal sealed class IntegrationEventsInterceptor : SaveChangesInterceptor
{
    private readonly IIntegrationEventDispatcher _integrationEventDispatcher;

    private bool _isDispatching;

    public IntegrationEventsInterceptor(IIntegrationEventDispatcher integrationEventDispatcher)
    {
        EnsureArg.IsNotNull(integrationEventDispatcher, nameof(integrationEventDispatcher));

        _integrationEventDispatcher = integrationEventDispatcher;
    }

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        ProcessIntegrationEventsAsync(eventData.Context!)
            .GetAwaiter()
            .GetResult();
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await ProcessIntegrationEventsAsync(eventData.Context!).ConfigureAwait(false);
        return result;
    }

    private async Task ProcessIntegrationEventsAsync(DbContext dbContext)
    {
        if (_isDispatching)
        {
            return;
        }

        _isDispatching = true;
        try
        {
            var integrationEvents = dbContext.ChangeTracker.Entries<DomainEntity>()
                .SelectMany((entityEntry) => entityEntry.Entity.ReleaseIntegrationEvents())
                .ToList();
            if (integrationEvents.Count == 0)
            {
                return;
            }

            foreach (var integrationEvent in integrationEvents)
            {
                await _integrationEventDispatcher.DispatchAsync(
                        integrationEvent,
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }

            dbContext.ChangeTracker.DetectChanges();
        }
        finally
        {
            _isDispatching = false;
        }
    }
}
