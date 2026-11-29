using DlnaServer.Persistence;
using DlnaServer.UnitTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// The production persistence registration, with <see cref="UntaggedCommandGuard"/> added to the
    /// context, so an untagged query an integration test reaches fails it (ADR 0041).
    /// </summary>
    /// <remarks>
    /// Added through <c>ConfigureDbContext</c> rather than through a parameter on
    /// <see cref="PersistenceServiceCollectionExtensions.AddDlnaPersistence"/>, so production code carries
    /// nothing for it. <c>AddInterceptors</c> appends, so the production interceptors stay in place.
    /// </remarks>
    internal static class GuardedPersistence
    {
        public static IServiceCollection AddGuardedDlnaPersistence(
            this IServiceCollection services,
            string connectionString)
        {
            return services
                .AddDlnaPersistence(connectionString)
                .ConfigureDbContext<DlnaDbContext>(
                    static options => options.AddInterceptors(UntaggedCommandGuard.Instance),
                    ServiceLifetime.Singleton);
        }
    }
}
