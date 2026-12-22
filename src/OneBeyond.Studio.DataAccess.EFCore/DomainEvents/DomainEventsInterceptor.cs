using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EnsureThat;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OneBeyond.Studio.Application.SharedKernel.AmbientContexts;
using OneBeyond.Studio.Application.SharedKernel.DomainEvents;
using OneBeyond.Studio.Domain.SharedKernel.DomainEvents;
using OneBeyond.Studio.Domain.SharedKernel.Entities;

namespace OneBeyond.Studio.DataAccess.EFCore.DomainEvents;

using EntityDomainEventList = IReadOnlyCollection<(DomainEntity Entity, IReadOnlyCollection<DomainEvent> DomainEvents)>;

internal sealed class DomainEventsInterceptor : SaveChangesInterceptor
{
    private readonly IPreSaveDomainEventDispatcher _preSaveDomainEventDispatcher;
    private readonly IAmbientContextAccessor? _ambientContextAccessor;

    private bool _isDispatching;

    public DomainEventsInterceptor(
        IPreSaveDomainEventDispatcher preSaveDomainEventDispatcher,
        IEnumerable<IAmbientContextAccessor> ambientContextAccessors)
    {
        EnsureArg.IsNotNull(preSaveDomainEventDispatcher, nameof(preSaveDomainEventDispatcher));
        EnsureArg.IsNotNull(ambientContextAccessors, nameof(ambientContextAccessors));

        _preSaveDomainEventDispatcher = preSaveDomainEventDispatcher;
        _ambientContextAccessor = ambientContextAccessors.SingleOrDefault();
    }

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        ProcessDomainEventsAsync(eventData.Context!)
            .GetAwaiter()
            .GetResult();
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await ProcessDomainEventsAsync(eventData.Context!).ConfigureAwait(false);
        return result;
    }

    private async Task ProcessDomainEventsAsync(DbContext dbContext)
    {
        if (_isDispatching)
        {
            return;
        }

        _isDispatching = true;
        try
        {
            var entityDomainEvents = CollectDomainEvents(dbContext);
            if (entityDomainEvents.Count == 0)
            {
                return;
            }

            await DispatchDomainEventsAsync(entityDomainEvents).ConfigureAwait(false);

            dbContext.ChangeTracker.DetectChanges();

            var ambientContext = _ambientContextAccessor?.AmbientContext;
            var activity = Activity.Current;
            dbContext.Set<RaisedDomainEvent>().AddRange(
                entityDomainEvents.SelectMany(
                    (item) => item.DomainEvents.Select(
                        (domainEvent) => new RaisedDomainEvent(item.Entity, domainEvent, ambientContext, activity))));

            if (CollectDomainEvents(dbContext).Count > 0)
            {
                throw new InvalidOperationException("Raising domain events in pre-save domain event handlers is not allowed.");
            }
        }
        finally
        {
            _isDispatching = false;
        }
    }

    private async Task DispatchDomainEventsAsync(EntityDomainEventList entityDomainEvents)
    {
        foreach (var (_, domainEvents) in entityDomainEvents)
        {
            foreach (var domainEvent in domainEvents)
            {
                await _preSaveDomainEventDispatcher.DispatchAsync(
                        domainEvent,
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
    }

    private static EntityDomainEventList CollectDomainEvents(DbContext dbContext)
        => dbContext.ChangeTracker.Entries<DomainEntity>()
            .Select((entityEntry) => (entityEntry.Entity, DomainEvents: entityEntry.Entity.ReleaseDomainEvents()))
            .Where((item) => item.DomainEvents.Count > 0)
            .ToList();
}
