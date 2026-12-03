using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace OneBeyond.Studio.DataAccess.EFCore.RelationalTypeMappings;

/// <summary>
/// Registers <see cref="SmartEnumTypeMappingSourcePlugin"/> in the EF Core internal service provider.
/// </summary>
internal sealed class SmartEnumTypeMappingOptionsExtension : IDbContextOptionsExtension
{
    public SmartEnumTypeMappingOptionsExtension()
    {
        Info = new ExtensionInfo(this);
    }

    public DbContextOptionsExtensionInfo Info { get; }

    public void ApplyServices(IServiceCollection services)
        => services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IRelationalTypeMappingSourcePlugin, SmartEnumTypeMappingSourcePlugin>());

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo : DbContextOptionsExtensionInfo
    {
        public ExtensionInfo(IDbContextOptionsExtension extension)
            : base(extension)
        {
        }

        public override bool IsDatabaseProvider => false;

        public override string LogFragment => string.Empty;

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other)
            => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo)
            => debugInfo["OneBeyond:SmartEnumTypeMapping"] = "1";
    }
}

internal static class SmartEnumTypeMappingDbContextOptionsBuilderExtensions
{
    public static DbContextOptionsBuilder AddSmartEnumTypeMapping(this DbContextOptionsBuilder optionsBuilder)
    {
        var infrastructure = (IDbContextOptionsBuilderInfrastructure)optionsBuilder;
        if (optionsBuilder.Options.FindExtension<SmartEnumTypeMappingOptionsExtension>() is null)
        {
            infrastructure.AddOrUpdateExtension(new SmartEnumTypeMappingOptionsExtension());
        }
        return optionsBuilder;
    }
}
