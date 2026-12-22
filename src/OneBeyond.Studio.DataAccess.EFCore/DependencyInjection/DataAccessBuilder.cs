using System;
using System.Transactions;
using EnsureThat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBeyond.Studio.Application.SharedKernel.AmbientContexts;
using OneBeyond.Studio.Application.SharedKernel.DomainEvents;
using OneBeyond.Studio.Application.SharedKernel.IntegrationEvents;
using OneBeyond.Studio.Application.SharedKernel.UnitsOfWork;
using OneBeyond.Studio.DataAccess.EFCore.DomainEvents;
using OneBeyond.Studio.DataAccess.EFCore.IntegrationEvents;
using OneBeyond.Studio.DataAccess.EFCore.Options;
using OneBeyond.Studio.DataAccess.EFCore.Projections;
using OneBeyond.Studio.DataAccess.EFCore.RelationalTypeMappings;
using OneBeyond.Studio.DataAccess.EFCore.UnitsOfWork;
using Z.EntityFramework.Extensions;

namespace OneBeyond.Studio.DataAccess.EFCore.DependencyInjection;

internal abstract class DataAccessBuilder : IDataAccessBuilder
{
    protected DataAccessBuilder(IServiceCollection services)
    {
        EnsureArg.IsNotNull(services, nameof(services));

        EntityFrameworkManager.IsCommunity = true; //To raise an exception in case if any paid features of Z.EntityFramework.Extensions library are used.
        AreDomainEventsEnabled = false;
        Services = services;
    }

    protected bool AreDomainEventsEnabled { get; private set; }
    protected bool AreIntegrationEventsEnabled { get; private set; }
    protected IServiceCollection Services { get; }

    public IDataAccessBuilder WithDomainEvents()
    {
        AreDomainEventsEnabled = true;
        Services.AddTransient<IPreSaveDomainEventDispatcher, DIBasedPreSaveDomainEventDispatcher>();
        Services.AddTransient<IPostSaveDomainEventDispatcher, DIBasedPostSaveDomainEventDispatcher>();
        return this;
    }

    public IDataAccessBuilder WithDomainAndIntegrationEvents<TIntegrationEventDispatcher>()
        where TIntegrationEventDispatcher : class, IIntegrationEventDispatcher
    {
        AreIntegrationEventsEnabled = true;
        Services.AddTransient<IIntegrationEventDispatcher, TIntegrationEventDispatcher>();

        return WithDomainEvents();
    }

    public IDataAccessBuilder WithDomainAndIntegrationEvents()
        => WithDomainAndIntegrationEvents<DIBasedIntegrationEventDispatcher>();

    public IDataAccessBuilder WithUnitOfWork(TimeSpan? timeout = default, IsolationLevel? isolationLevel = default)
    {
        Services.Configure<UnitOfWorkOptions>(
            (unitOfWorkOptions) =>
            {
                unitOfWorkOptions.Timeout = timeout;
                unitOfWorkOptions.IsolationLevel = isolationLevel;
            });
        Services.AddScoped<IUnitOfWork, UnitOfWork>();
        return this;
    }
}

internal sealed class DataAccessBuilder<TDbContext> : DataAccessBuilder
    where TDbContext : DbContext
{
    public DataAccessBuilder(
        IServiceCollection services,
        DataAccessOptions options,
        Action<IServiceProvider, DbContextOptionsBuilder<TDbContext>> configureDbContext,
        Func<IServiceProvider, DbContextOptions<TDbContext>, bool, TDbContext> createDbContext)
        : base(services)
    {
        EnsureArg.IsNotNull(options, nameof(options));
        EnsureArg.IsNotNull(configureDbContext, nameof(configureDbContext));
        EnsureArg.IsNotNull(createDbContext, nameof(createDbContext));

        Services.AddSingleton(options);

        Services.AddScoped(
            (serviceProvider) =>
            {
                var options = serviceProvider.GetRequiredService<DataAccessOptions>();
                var dbContextOptionsBuilder = new DbContextOptionsBuilder<TDbContext>();
                dbContextOptionsBuilder.UseApplicationServiceProvider(serviceProvider); // Logging won't be configured for EF if it is not used. Maybe, it deprecates the registrations commented above as well.
                dbContextOptionsBuilder.EnableDetailedErrors(options.EnableDetailedErrors);
                dbContextOptionsBuilder.EnableSensitiveDataLogging(options.EnableSensitiveDataLogging);
                AddEventInterceptors(serviceProvider, dbContextOptionsBuilder);
                configureDbContext(serviceProvider, dbContextOptionsBuilder);
                dbContextOptionsBuilder.AddSmartEnumTypeMapping();
                var dbContextOptions = dbContextOptionsBuilder.Options;
                return createDbContext(serviceProvider, dbContextOptions, AreDomainEventsEnabled);
            });

        Services.AddSingleton(typeof(IEntityTypeProjections<>), typeof(EntityTypeProjections<>));
    }

    private void AddEventInterceptors(
        IServiceProvider serviceProvider,
        DbContextOptionsBuilder dbContextOptionsBuilder)
    {
        if (AreDomainEventsEnabled)
        {
            dbContextOptionsBuilder.AddInterceptors(
                new DomainEventsInterceptor(
                    serviceProvider.GetRequiredService<IPreSaveDomainEventDispatcher>(),
                    serviceProvider.GetServices<IAmbientContextAccessor>()));
        }

        if (AreIntegrationEventsEnabled)
        {
            dbContextOptionsBuilder.AddInterceptors(
                new IntegrationEventsInterceptor(
                    serviceProvider.GetRequiredService<IIntegrationEventDispatcher>()));
        }
    }
}
