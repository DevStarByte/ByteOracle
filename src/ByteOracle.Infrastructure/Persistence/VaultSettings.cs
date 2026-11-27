using System.Text.Json;
using ByteOracle.Application.Settings;
using ByteOracle.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace ByteOracle.Infrastructure.Persistence;

internal sealed class VaultSettings(IVaultDatabase database) : IVaultSettings
{
    public async Task<T> GetAsync<T>(VaultSettingKey<T> key, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var row = await context.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key.Name, cancellationToken);
        if (row is null)
        {
            return key.DefaultValue;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(row.ValueJson) ?? key.DefaultValue;
        }
        catch (JsonException)
        {
            return key.DefaultValue;
        }
    }

    public async Task SetAsync<T>(VaultSettingKey<T> key, T value, CancellationToken cancellationToken = default)
    {
        await using var context = database.CreateContext();
        var json = JsonSerializer.Serialize(value);
        var row = await context.Settings.FirstOrDefaultAsync(s => s.Key == key.Name, cancellationToken);
        if (row is null)
        {
            context.Settings.Add(new VaultSetting(key.Name, json));
        }
        else
        {
            row.ValueJson = json;
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
