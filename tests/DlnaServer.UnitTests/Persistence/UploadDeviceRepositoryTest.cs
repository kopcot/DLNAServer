using System.Data.Common;
using DlnaServer.Core.Contracts;
using DlnaServer.Persistence;
using DlnaServer.Persistence.Entities;
using DlnaServer.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DlnaServer.UnitTests.Persistence
{
    /// <summary>
    /// Covers the row that answers when the browser's own memory of the destination is gone.
    /// </summary>
    [TestFixture]
    internal sealed class UploadDeviceRepositoryTest
    {
        private const string Fingerprint = "8E9B2C1D4A5F6071";

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task GetLastDestinationAsync_ForADeviceThatHasNeverUploaded_ReturnsNull()
        {
            // Arrange
            await using var context = _database.CreateContext();
            var repository = CreateRepository(context);

            // Act
            var destination = await repository.GetLastDestinationAsync(Fingerprint, CancellationToken.None);

            // Assert
            destination.Should().BeNull(
                "because a first visit has nothing to prefill, and the page must offer the plain default "
                + "rather than fail");
        }

        [Test]
        public async Task RecordAsync_ForANewDevice_StoresTheDestination()
        {
            // Arrange
            await using var context = _database.CreateContext();
            var repository = CreateRepository(context);

            // Act
            await repository.RecordAsync(Device("/share/Media/Films"), CancellationToken.None);

            // Assert
            var destination = await repository.GetLastDestinationAsync(Fingerprint, CancellationToken.None);

            destination.Should().Be("/share/Media/Films",
                "because the whole point of the row is that the same device is offered the same folder "
                + "again after it has cleared its browser");
        }

        [Test]
        public async Task RecordAsync_ForADeviceThatHasUploadedBefore_ReplacesTheDestinationAndAddsToTheCount()
        {
            // Arrange
            await using var context = _database.CreateContext();
            var repository = CreateRepository(context);

            await repository.RecordAsync(Device("/share/Media/Films"), CancellationToken.None);

            // Act
            await repository.RecordAsync(Device("/share/Media/Music"), CancellationToken.None);

            // Assert
            var destination = await repository.GetLastDestinationAsync(Fingerprint, CancellationToken.None);

            destination.Should().Be("/share/Media/Music",
                "because the folder offered is the one last used, not the one first used");

            await using var reading = _database.CreateContext();

            reading.UploadDevices.TagWith("test").Should().ContainSingle(
                "because a device has exactly one row - the unique index on the fingerprint is what stops "
                + "a second upload from a known device inserting a duplicate")
                .Which.UploadCount.Should().Be(4,
                    "because the file count is a running total across every upload the device has made");
        }

        [Test]
        public async Task RecordAsync_StampsTheUploadWithTheInjectedClock()
        {
            // Arrange
            var now = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
            await using var context = _database.CreateContext();
            var repository = CreateRepository(context, new MutableTimeProvider(now));

            // Act
            await repository.RecordAsync(Device("/share/Media/Films"), CancellationToken.None);

            // Assert
            await using var reading = _database.CreateContext();

            reading.UploadDevices.TagWith("test").Should().ContainSingle(
                    "because one device uploaded once")
                .Which.LastUploadUtc.Should().Be(now.UtcDateTime,
                    "because the time comes from the TimeProvider the rest of the persistence layer uses, "
                    + "so a test or a replaced clock sees the same instant everywhere");
        }

        /// <summary>
        /// The upload controller can catch only <see cref="DbException"/>, so a failed save must arrive as one.
        /// </summary>
        [Test]
        public async Task RecordAsync_WhenTheSaveFails_ThrowsTheProviderException()
        {
            // Arrange
            await using var context = _database.CreateContext();
            var repository = CreateRepository(context);

            // Pending in the tracker but not in the table, so the repository's lookup misses it and the
            // save inserts the fingerprint twice against its unique index.
            _ = context.UploadDevices.Add(new UploadDeviceEntity
            {
                Fingerprint = Fingerprint,
                RemoteAddress = "192.168.1.51",
                UserAgent = "Mozilla/5.0 (Android)",
                LastDestination = "/share/Media/Other",
            });

            // Act
            var act = () => repository.RecordAsync(Device("/share/Media/Films"), CancellationToken.None);

            // Assert
            await act.Should().ThrowAsync<DbException>(
                "because EF's DbUpdateException does not derive from DbException, and the caller outside "
                + "Persistence cannot name the EF type to catch it");
        }

        /// <summary>
        /// The table is capped, so a LAN of changing addresses cannot grow it forever. The device dropped is
        /// the one that uploaded least recently, and a known device's repeat upload never evicts anything.
        /// </summary>
        [Test]
        public async Task RecordAsync_ANewDevicePastTheCap_ForgetsTheLeastRecentlySeen()
        {
            // Arrange
            var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var now = new MutableTimeProvider(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));

            await using (var seeding = _database.CreateContext())
            {
                // The oldest is seeded last, so the eviction has to order by time rather than by insertion.
                for (var index = UploadDeviceRepository.MaxDevices - 1; index >= 0; index--)
                {
                    _ = seeding.UploadDevices.Add(new UploadDeviceEntity
                    {
                        Fingerprint = $"device-{index:D4}",
                        RemoteAddress = "192.168.1.60",
                        UserAgent = "Mozilla/5.0",
                        LastDestination = "/share/Media/Films",
                        LastUploadUtc = start.AddMinutes(index),
                        UploadCount = 1,
                    });
                }

                _ = await seeding.SaveChangesAsync(CancellationToken.None);
            }

            await using var context = _database.CreateContext();
            var repository = CreateRepository(context, now);

            // Act
            await repository.RecordAsync(device: Device("/share/Media/Films"), cancellationToken: CancellationToken.None);
            await repository.RecordAsync(device: Device("/share/Media/Music"), cancellationToken: CancellationToken.None);

            // Assert
            await using var reading = _database.CreateContext();
            var fingerprints = await reading.UploadDevices
                .Select(static d => d.Fingerprint)
                .TagWith("test")
                .ToListAsync(CancellationToken.None);

            fingerprints.Should().HaveCount(UploadDeviceRepository.MaxDevices,
                "because the 1,001st device takes the place of one already known, and a repeat upload adds none");
            fingerprints.Should().Contain(Fingerprint, "because the device that just uploaded is the most recent one");
            fingerprints.Should().NotContain("device-0000",
                "because the device forgotten is the one that uploaded least recently, not the one inserted first");
            fingerprints.Should().Contain("device-0001", "because exactly one device is forgotten for one new one");
        }

        /// <summary>
        /// A clock set back - a NAS whose time was corrected - stamps the new device older than every one
        /// already known. It is still the device just remembered, so it must not be the one forgotten.
        /// </summary>
        [Test]
        public async Task RecordAsync_ANewDevicePastTheCapStampedOlderThanAll_KeepsTheNewDevice()
        {
            // Arrange
            await SeedFullTableAsync(new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));
            var earlier = new MutableTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
            await using var context = _database.CreateContext();
            var repository = CreateRepository(context, earlier);

            // Act
            await repository.RecordAsync(device: Device("/share/Media/Films"), cancellationToken: CancellationToken.None);

            // Assert
            await using var reading = _database.CreateContext();
            var fingerprints = await reading.UploadDevices
                .Select(static d => d.Fingerprint)
                .TagWith("test")
                .ToListAsync(CancellationToken.None);

            fingerprints.Should().HaveCount(UploadDeviceRepository.MaxDevices,
                "because the cap still holds when the new device is the oldest by the clock");
            fingerprints.Should().Contain(Fingerprint,
                "because the device just saved is never a candidate for eviction, whatever its timestamp");
            fingerprints.Should().NotContain("device-0000", "because the least recent of the others makes room instead");
        }

        /// <summary>
        /// Forgetting old devices runs after the new one is saved. When that delete fails the device is still
        /// remembered, so the caller must not hear a failure - the controller would log "not remembered".
        /// </summary>
        [Test]
        public async Task RecordAsync_WhenEvictionFails_KeepsTheSavedDeviceAndLogsTheEvictionFailure()
        {
            // Arrange
            await SeedFullTableAsync(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            await using (var blocking = _database.CreateContext())
            {
                _ = await blocking.Database.ExecuteSqlRawAsync(
                    "-- test\nCREATE TRIGGER refuse_delete BEFORE DELETE ON UploadDevices BEGIN SELECT RAISE(ABORT, 'refused'); END;",
                    CancellationToken.None);
            }

            var logger = new EventIdLogger();
            await using var context = _database.CreateContext();
            var repository = new UploadDeviceRepository(
                dbContext: context,
                timeProvider: new MutableTimeProvider(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)),
                logger: logger);

            // Act
            var act = () => repository.RecordAsync(device: Device("/share/Media/Films"), cancellationToken: CancellationToken.None);

            // Assert
            await act.Should().NotThrowAsync("because the device was saved, and only the clean-up after it failed");
            var destination = await repository.GetLastDestinationAsync(fingerprint: Fingerprint, cancellationToken: CancellationToken.None);
            destination.Should().Be("/share/Media/Films", "because the save committed before the eviction ran");
            logger.EventIds.Should().Equal([2], "because the eviction failure is logged under its own event, once");
        }

        private static UploadDeviceRepository CreateRepository(
            DlnaDbContext context,
            TimeProvider? timeProvider = null)
        {
            return new UploadDeviceRepository(
                dbContext: context,
                timeProvider: timeProvider ?? TimeProvider.System,
                logger: NullLogger<UploadDeviceRepository>.Instance);
        }

        // MaxDevices other devices, one minute apart from start, device-0000 the least recent.
        private async Task SeedFullTableAsync(DateTime start)
        {
            await using var seeding = _database.CreateContext();

            for (var index = 0; index < UploadDeviceRepository.MaxDevices; index++)
            {
                _ = seeding.UploadDevices.Add(new UploadDeviceEntity
                {
                    Fingerprint = $"device-{index:D4}",
                    RemoteAddress = "192.168.1.60",
                    UserAgent = "Mozilla/5.0",
                    LastDestination = "/share/Media/Films",
                    LastUploadUtc = start.AddMinutes(index),
                    UploadCount = 1,
                });
            }

            _ = await seeding.SaveChangesAsync(CancellationToken.None);
        }

        private static UploadDeviceUpdateDto Device(string destination)
        {
            return new UploadDeviceUpdateDto
            {
                Fingerprint = Fingerprint,
                RemoteAddress = "192.168.1.50",
                UserAgent = "Mozilla/5.0 (Android)",
                AcceptLanguage = "en-GB,en;q=0.9",
                Destination = destination,
                FileCount = 2,
            };
        }

        private sealed class EventIdLogger : ILogger<UploadDeviceRepository>
        {
            public List<int> EventIds { get; } = [];

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
            {
                return null;
            }

            public bool IsEnabled(LogLevel logLevel)
            {
                return true;
            }

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                EventIds.Add(eventId.Id);
            }
        }
    }
}
