using Autofac;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OneBeyond.Studio.Application.SharedKernel.DomainEvents;
using OneBeyond.Studio.Application.SharedKernel.IntegrationEvents;
using OneBeyond.Studio.DataAccess.EFCore.DependencyInjection;
using OneBeyond.Studio.DataAccess.EFCore.Tests.Entities.PurchaseOrders;
using OneBeyond.Studio.Domain.SharedKernel.DomainEvents;
using OneBeyond.Studio.Domain.SharedKernel.IntegrationEvents;
using Xunit;

namespace OneBeyond.Studio.DataAccess.EFCore.Tests;

public sealed class SaveChangesEventsTests : InMemoryTestsBase
{
    private readonly EventLog _eventLog = new();
    private readonly AddedEntitiesInterceptor _consumerInterceptor = new();

    public SaveChangesEventsTests()
        : base(withDomainEvents: true)
    {
    }

    public enum SaveMethod
    {
        Sync,
        SyncWithAcceptAllChanges,
        Async,
        AsyncWithAcceptAllChanges
    }

    protected override void ConfigureDbContext(DbContextOptionsBuilder dbContextOptionsBuilder)
        => dbContextOptionsBuilder.AddInterceptors(_consumerInterceptor);

    protected override void ConfigureEvents(IDataAccessBuilder dataAccessBuilder)
        => dataAccessBuilder.WithDomainAndIntegrationEvents<RecordingIntegrationEventDispatcher>();

    protected override void ConfigureTestServices(
        IConfiguration configuration,
        ContainerBuilder containerBuilder)
    {
        base.ConfigureTestServices(configuration, containerBuilder);

        containerBuilder.RegisterInstance(_eventLog);
        containerBuilder.RegisterType<RecordingPreSaveHandler>()
            .As<IPreSaveDomainEventHandler<VendorChanged>>()
            .InstancePerLifetimeScope();
    }

    [Theory]
    [InlineData(SaveMethod.Sync)]
    [InlineData(SaveMethod.SyncWithAcceptAllChanges)]
    [InlineData(SaveMethod.Async)]
    [InlineData(SaveMethod.AsyncWithAcceptAllChanges)]
    public async Task Every_save_overload_dispatches_each_event_once(SaveMethod saveMethod)
    {
        var dbContext = GetDbContext();
        var vendor = AddVendor(dbContext, "Acme");
        vendor.RaiseDomainEvent(new VendorChanged("domain"));
        vendor.RaiseIntegrationEvent(new VendorPublished("integration"));

        await SaveAsync(dbContext, saveMethod);
        await SaveAsync(dbContext, saveMethod);

        Assert.Equal(["domain", "integration"], _eventLog.Dispatched);
        Assert.Equal(1, await CountInNewScopeAsync<RaisedDomainEvent>());
    }

    [Theory]
    [InlineData(SaveMethod.Sync)]
    [InlineData(SaveMethod.Async)]
    public async Task Changes_made_by_a_pre_save_handler_are_saved(SaveMethod saveMethod)
    {
        _eventLog.OnPreSaveAsync = (handlerDbContext) =>
        {
            handlerDbContext.Set<Vendor>().Local.Single().UpdateName("Renamed");
            AddVendor(handlerDbContext, "Added by handler");
            return Task.CompletedTask;
        };
        var dbContext = GetDbContext();
        AddVendor(dbContext, "Acme");
        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        dbContext.Set<Vendor>().Local.Single().RaiseDomainEvent(new VendorChanged("domain"));

        await SaveAsync(dbContext, saveMethod);

        using var serviceScope = ServiceProvider.CreateScope();
        var names = await GetDbContext(serviceScope.ServiceProvider).Set<Vendor>()
            .Select((vendor) => vendor.Name)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["Added by handler", "Renamed"], names.Order());
    }

    [Fact]
    public async Task Interceptors_added_by_the_consumer_see_changes_made_by_pre_save_handlers()
    {
        _eventLog.OnPreSaveAsync = (handlerDbContext) =>
        {
            AddVendor(handlerDbContext, "Added by handler");
            return Task.CompletedTask;
        };
        var dbContext = GetDbContext();
        AddVendor(dbContext, "Acme").RaiseDomainEvent(new VendorChanged("domain"));

        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, _consumerInterceptor.AddedEntities.OfType<Vendor>().Count());
        Assert.Single(_consumerInterceptor.AddedEntities.OfType<RaisedDomainEvent>());
    }

    [Theory]
    [InlineData(SaveMethod.Sync)]
    [InlineData(SaveMethod.Async)]
    public async Task A_save_nested_in_a_pre_save_handler_leaves_domain_events_undispatched(SaveMethod saveMethod)
    {
        var dbContext = GetDbContext();
        var vendor = AddVendor(dbContext, "Acme");
        vendor.RaiseDomainEvent(new VendorChanged("outer"));
        var nestedVendor = default(Vendor);
        _eventLog.OnPreSaveAsync = async (handlerDbContext) =>
        {
            _eventLog.OnPreSaveAsync = null;
            nestedVendor = AddVendor(handlerDbContext, "Nested");
            nestedVendor.RaiseDomainEvent(new VendorChanged("nested"));
            await SaveAsync(handlerDbContext, saveMethod);
            Assert.Single(nestedVendor.ReleaseDomainEvents());
        };

        await SaveAsync(dbContext, saveMethod);

        Assert.Equal(["outer"], _eventLog.Dispatched);
        Assert.Equal(2, await CountInNewScopeAsync<Vendor>());
        Assert.Equal(1, await CountInNewScopeAsync<RaisedDomainEvent>());
    }

    [Fact]
    public async Task Integration_events_raised_by_a_pre_save_handler_are_dispatched_in_the_same_save()
    {
        var dbContext = GetDbContext();
        var vendor = AddVendor(dbContext, "Acme");
        vendor.RaiseDomainEvent(new VendorChanged("domain"));
        _eventLog.OnPreSaveAsync = (_) =>
        {
            vendor.RaiseIntegrationEvent(new VendorPublished("integration"));
            return Task.CompletedTask;
        };

        await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["domain", "integration"], _eventLog.Dispatched);
    }

    [Theory]
    [InlineData(SaveMethod.Sync)]
    [InlineData(SaveMethod.Async)]
    public async Task Raising_a_domain_event_in_a_pre_save_handler_fails_that_save_only(SaveMethod saveMethod)
    {
        var dbContext = GetDbContext();
        var vendor = AddVendor(dbContext, "Acme");
        vendor.RaiseDomainEvent(new VendorChanged("first"));
        _eventLog.OnPreSaveAsync = (_) =>
        {
            vendor.RaiseDomainEvent(new VendorChanged("not allowed"));
            return Task.CompletedTask;
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => SaveAsync(dbContext, saveMethod));
        Assert.Equal(0, await CountInNewScopeAsync<Vendor>());

        _eventLog.OnPreSaveAsync = null;
        vendor.RaiseDomainEvent(new VendorChanged("second"));
        await SaveAsync(dbContext, saveMethod);

        Assert.Equal(["first", "second"], _eventLog.Dispatched);
    }

    private DbContexts.DbContext GetDbContext()
        => GetDbContext(ServiceProvider);

    private static DbContexts.DbContext GetDbContext(IServiceProvider serviceProvider)
        => serviceProvider.GetRequiredService<DbContexts.DbContext>();

    private static Vendor AddVendor(DbContext dbContext, string name)
        => dbContext.Set<Vendor>().Add(new Vendor(name)).Entity;

    private async Task<int> CountInNewScopeAsync<TEntity>()
        where TEntity : class
    {
        using var serviceScope = ServiceProvider.CreateScope();
        return await GetDbContext(serviceScope.ServiceProvider).Set<TEntity>()
            .CountAsync(TestContext.Current.CancellationToken);
    }

    private static async Task SaveAsync(DbContext dbContext, SaveMethod saveMethod)
    {
        switch (saveMethod)
        {
            case SaveMethod.Sync:
                dbContext.SaveChanges();
                break;
            case SaveMethod.SyncWithAcceptAllChanges:
                dbContext.SaveChanges(acceptAllChangesOnSuccess: true);
                break;
            case SaveMethod.Async:
                await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
                break;
            case SaveMethod.AsyncWithAcceptAllChanges:
                await dbContext.SaveChangesAsync(
                    acceptAllChangesOnSuccess: true,
                    TestContext.Current.CancellationToken);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(saveMethod));
        }
    }

    private sealed class EventLog
    {
        public List<string> Dispatched { get; } = [];
        public Func<DbContext, Task>? OnPreSaveAsync { get; set; }
    }

    private sealed class VendorChanged(string name) : DomainEvent(DateTimeOffset.UtcNow)
    {
        public string Name { get; } = name;
    }

    private sealed class VendorPublished(string name) : IntegrationEvent
    {
        public string Name { get; } = name;
    }

    private sealed class RecordingPreSaveHandler(EventLog eventLog, DbContexts.DbContext dbContext)
        : IPreSaveDomainEventHandler<VendorChanged>
    {
        public Task HandleAsync(VendorChanged domainEvent, CancellationToken cancellationToken)
        {
            eventLog.Dispatched.Add(domainEvent.Name);
            return eventLog.OnPreSaveAsync?.Invoke(dbContext) ?? Task.CompletedTask;
        }
    }

    private sealed class RecordingIntegrationEventDispatcher(EventLog eventLog) : IIntegrationEventDispatcher
    {
        public Task DispatchAsync(IntegrationEvent integrationEvent, CancellationToken cancellationToken)
        {
            eventLog.Dispatched.Add(((VendorPublished)integrationEvent).Name);
            return Task.CompletedTask;
        }
    }

    private sealed class AddedEntitiesInterceptor : SaveChangesInterceptor
    {
        public List<object> AddedEntities { get; } = [];

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            AddedEntities.AddRange(
                eventData.Context!.ChangeTracker.Entries()
                    .Where((entry) => entry.State == EntityState.Added)
                    .Select((entry) => entry.Entity));
            return ValueTask.FromResult(result);
        }
    }
}
