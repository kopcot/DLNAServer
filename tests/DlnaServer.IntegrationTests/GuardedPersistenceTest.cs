using DlnaServer.Core.Configuration;
using DlnaServer.Persistence;
using DlnaServer.Persistence.Interceptors;
using DlnaServer.UnitTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DlnaServer.IntegrationTests
{
    [TestFixture]
    internal sealed class GuardedPersistenceTest
    {
        [Test]
        public void AddGuardedDlnaPersistence_AddsTheGuardBesideTheProductionInterceptors()
        {
            // Arrange
            var services = new ServiceCollection();
            _ = services.AddLogging();
            _ = services.AddSingleton<IOptionsMonitor<DlnaOptions>>(new StaticOptionsMonitor<DlnaOptions>(new DlnaOptions()));
            _ = services.AddGuardedDlnaPersistence("Data Source=unused.sqlite");

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            // Act
            var interceptors = scope.ServiceProvider.GetRequiredService<DlnaDbContext>()
                .GetService<IDbContextOptions>()
                .FindExtension<CoreOptionsExtension>()!
                .Interceptors!
                .Select(static interceptor => interceptor.GetType())
                .ToList();

            // Assert
            interceptors.Should().Equal(
                [typeof(SqlitePragmaInterceptor), typeof(SlowQueryInterceptor), typeof(UntaggedCommandGuard)],
                "because the guard is appended to the pooled context's options, never in place of what production registers");
        }
    }
}
