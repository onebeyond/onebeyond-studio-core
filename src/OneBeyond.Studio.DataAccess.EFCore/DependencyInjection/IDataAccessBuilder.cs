using System;
using System.Transactions;
using OneBeyond.Studio.Application.SharedKernel.IntegrationEvents;

namespace OneBeyond.Studio.DataAccess.EFCore.DependencyInjection;

/// <summary>
/// Configures infrastructure.
/// </summary>
public interface IDataAccessBuilder
{
    /// <summary>
    /// Enables unit of work.
    /// </summary>
    /// <param name="timeout"></param>
    /// <param name="isolationLevel"></param>
    /// <returns></returns>
    IDataAccessBuilder WithUnitOfWork(TimeSpan? timeout = default, IsolationLevel? isolationLevel = default);

    /// <summary>
    /// Enables domain events.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A <c>SaveChanges</c> override must call <c>base.SaveChanges</c> even when the change tracker has no changes, or
    /// the context dispatches no events.
    /// </para>
    /// <para>
    /// A <see cref="Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor"/> sees changes made by pre-save
    /// handlers. <see cref="Microsoft.EntityFrameworkCore.DbContext.SavingChanges"/> subscribers and override code before
    /// <c>base.SaveChanges</c> do not. To audit those changes with Audit.NET, use <c>AuditSaveChangesInterceptor</c>, not
    /// <c>AuditDbContext</c>.
    /// </para>
    /// <para>
    /// If a handler throws, EF raises <see cref="Microsoft.EntityFrameworkCore.DbContext.SavingChanges"/> but not
    /// <see cref="Microsoft.EntityFrameworkCore.DbContext.SaveChangesFailed"/>.
    /// </para>
    /// </remarks>
    IDataAccessBuilder WithDomainEvents();

    /// <summary>
    /// Enables domain and integration events.
    /// </summary>
    /// <inheritdoc cref="WithDomainEvents" path="/remarks"/>
    IDataAccessBuilder WithDomainAndIntegrationEvents<TIntegrationEventDispatcher>()
        where TIntegrationEventDispatcher : class, IIntegrationEventDispatcher;

    /// <summary>
    /// Enables domain and integration events (using default DI dispatcher).
    /// </summary>
    /// <inheritdoc cref="WithDomainEvents" path="/remarks"/>
    IDataAccessBuilder WithDomainAndIntegrationEvents();
}
