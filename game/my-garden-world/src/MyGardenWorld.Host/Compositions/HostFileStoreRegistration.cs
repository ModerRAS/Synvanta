using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host;

/// <summary>Registration-time record of the path a file store was first registered with.</summary>
internal sealed record FileStorePathRegistration(Type StoreType, string FullPath);

/// <summary>
/// Registers a file store at most once per store type. A second composition registering the same
/// store type with the same path is a no-op (the first registration wins); a different path is a
/// configuration conflict and throws instead of silently shadowing the first store.
/// </summary>
public static class HostFileStoreRegistration
{
    public static void RegisterFileStoreOnce<TStore>(this IServiceCollection services, Func<IAtomicLedgerStorage, TStore> factory, string path)
        where TStore : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(factory);
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("A nonblank explicit file store path is required.", nameof(path));
        if (LedgerCatalog.Find(typeof(TStore)) is null)
            throw new InvalidOperationException($"File store {typeof(TStore).Name} is not registered in LedgerCatalog; register it in the catalog before composing it.");
        var fullPath = Path.GetFullPath(path);
        var existing = services.FirstOrDefault(descriptor =>
            descriptor.ImplementationInstance is FileStorePathRegistration registration && registration.StoreType == typeof(TStore));
        if (existing is not null)
        {
            var registration = (FileStorePathRegistration)existing.ImplementationInstance!;
            // Path.GetFullPath normalizes separators and "." / ".." but does not resolve
            // case or symlinks/aliases; on Windows compare case-insensitively.
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (string.Equals(registration.FullPath, fullPath, comparison)) return;
            throw new InvalidOperationException(
                $"File store {typeof(TStore).Name} is already registered with path '{registration.FullPath}'; cannot register it again with path '{fullPath}'.");
        }
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(IAtomicLedgerStorage)))
            services.AddSingleton<IAtomicLedgerStorage>(_ => new FileSystemLedgerStorage());
        services.AddSingleton(sp => factory(sp.GetRequiredService<IAtomicLedgerStorage>()));
        services.AddSingleton(new FileStorePathRegistration(typeof(TStore), fullPath));
    }
}
