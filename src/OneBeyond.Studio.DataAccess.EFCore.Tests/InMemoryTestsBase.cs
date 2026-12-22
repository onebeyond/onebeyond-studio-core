using Autofac;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OneBeyond.Studio.DataAccess.EFCore.DependencyInjection;
using OneBeyond.Studio.DataAccess.EFCore.Options;

namespace OneBeyond.Studio.DataAccess.EFCore.Tests;

public abstract class InMemoryTestsBase : TestsBase
{
    private readonly bool _withDomainEvents;

    protected InMemoryTestsBase(bool withDomainEvents)
        : base()
    {
        _withDomainEvents = withDomainEvents;
    }

    protected override void ConfigureTestServices(
        IConfiguration configuration,
        IServiceCollection serviceCollection)
    {
        var databaseName = Guid.NewGuid().ToString();

        var infrastructureBuilder = serviceCollection.AddDataAccess<DbContexts.DbContext>(
            new DataAccessOptions(),
            (serviceProvider, dbContextOptionsBuilder) =>
            {
                dbContextOptionsBuilder
                    .ConfigureWarnings((warnings) => warnings.Throw())
                    .UseInMemoryDatabase(databaseName)
                    .ReplaceService<IModelCacheKeyFactory, ModelCacheKeyFactory>();
                ConfigureDbContext(dbContextOptionsBuilder);
            },
            (serviceProvider, dbContextOptions, areDomainEventsEnabled) =>
                new DbContexts.DbContext(dbContextOptions, areDomainEventsEnabled));

        if (_withDomainEvents)
        {
            ConfigureEvents(infrastructureBuilder);
            serviceCollection.AddDbContextRaisedDomainEventReceiver<DbContexts.DbContext>();
        }
    }

    protected override void ConfigureTestServices(
        IConfiguration configuration,
        ContainerBuilder containerBuilder)
    {
    }

    protected virtual void ConfigureDbContext(DbContextOptionsBuilder dbContextOptionsBuilder)
    {
    }

    protected virtual void ConfigureEvents(IDataAccessBuilder dataAccessBuilder)
        => dataAccessBuilder.WithDomainEvents();

    private sealed class ModelCacheKeyFactory : IModelCacheKeyFactory
    {
        public object Create(Microsoft.EntityFrameworkCore.DbContext context, bool designTime)
            => context is DbContexts.DbContext dbContext
                ? (context.GetType(), dbContext.AreDomainEventsEnabled)
                : (object)context.GetType();
    }
}
