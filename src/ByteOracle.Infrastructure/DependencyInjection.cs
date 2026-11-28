using ByteOracle.Application.Abstractions;
using ByteOracle.Application.Dashboard;
using ByteOracle.Application.Files;
using ByteOracle.Application.Records;
using ByteOracle.Application.Relationships;
using ByteOracle.Application.Search;
using ByteOracle.Application.Settings;
using ByteOracle.Application.Vault;
using ByteOracle.Infrastructure.Files;
using ByteOracle.Infrastructure.Persistence;
using ByteOracle.Infrastructure.Storage;
using ByteOracle.Infrastructure.Queries;
using ByteOracle.Infrastructure.Records;
using ByteOracle.Infrastructure.Vault;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ByteOracle.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddByteOracleInfrastructure(this IServiceCollection services, Action<VaultCryptoOptions>? configure = null)
    {
        services.AddOptions<VaultCryptoOptions>().Configure(o => configure?.Invoke(o));
        services.TryAddSingleton<IClock, SystemClock>();
        services.AddSingleton<VaultService>();
        services.AddSingleton<IVaultService>(sp => sp.GetRequiredService<VaultService>());
        services.AddSingleton<IVaultDatabase>(sp => sp.GetRequiredService<VaultService>());
        services.AddSingleton<IVaultSettings, VaultSettings>();
        services.AddSingleton<IDashboardQueries, DashboardQueries>();
        services.AddSingleton<IDossierService, DossierService>();
        services.AddSingleton<IEntityService, EntityService>();
        services.AddSingleton<Application.Timeline.ITimelineService, TimelineService>();
        services.AddSingleton<ITaxonomyService, TaxonomyService>();
        services.AddSingleton<ISearchService, SearchService>();
        services.AddSingleton<IRelationshipService, RelationshipService>();
        services.AddSingleton<EncryptedBlobStore>();
        services.AddSingleton<IFileService, FileService>();
        services.AddSingleton<IFilePreviewService, FilePreviewService>();
        return services;
    }
}
