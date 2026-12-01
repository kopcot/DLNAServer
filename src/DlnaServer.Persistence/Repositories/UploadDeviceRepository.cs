using System.Data.Common;
using DlnaServer.Core.Contracts;
using DlnaServer.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace DlnaServer.Persistence.Repositories
{
    /// <inheritdoc cref="IUploadDeviceRepository"/>
    internal sealed partial class UploadDeviceRepository : IUploadDeviceRepository
    {
        /// <summary>
        /// The most devices remembered. A row is one browser on one machine, and nothing else ever removed
        /// one, so a LAN of changing addresses and browser updates grew the table without end.
        /// </summary>
        /// <remarks>
        /// <c>internal</c> so a test can fill the table to the cap without a thousand uploads.
        /// </remarks>
        internal const int MaxDevices = 1_000;

        private readonly DlnaDbContext _dbContext;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<UploadDeviceRepository> _logger;

        public UploadDeviceRepository(
            DlnaDbContext dbContext,
            TimeProvider timeProvider,
            ILogger<UploadDeviceRepository> logger)
        {
            _dbContext = dbContext;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        public Task<string?> GetLastDestinationAsync(
            string fingerprint,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);

            return _dbContext.UploadDevices
                .AsNoTracking()
                .Where(d => d.Fingerprint == fingerprint)
                .Select(static d => d.LastDestination)
                .TagWith(nameof(UploadDeviceRepository) + "." + nameof(GetLastDestinationAsync))
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <remarks>
        /// Tracked rather than projected, because this one reads its own row to add to a running total.
        /// </remarks>
        public async Task RecordAsync(
            UploadDeviceUpdateDto device,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(device);

            var existing = await _dbContext.UploadDevices
                .TagWith(nameof(UploadDeviceRepository) + "." + nameof(RecordAsync))
                .FirstOrDefaultAsync(d => d.Fingerprint == device.Fingerprint, cancellationToken);
            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            UploadDeviceEntity? added = null;

            if (existing is null)
            {
                added = new UploadDeviceEntity
                {
                    Fingerprint = device.Fingerprint,
                    RemoteAddress = device.RemoteAddress,
                    UserAgent = device.UserAgent,
                    AcceptLanguage = device.AcceptLanguage,
                    LastDestination = device.Destination,
                    LastUploadUtc = nowUtc,
                    UploadCount = device.FileCount,
                };
                _ = _dbContext.UploadDevices.Add(added);
            }
            else
            {
                // The address is re-read every time: a device on DHCP keeps its fingerprint and changes
                // its address, and the address that matters is the one it uploaded from last.
                existing.RemoteAddress = device.RemoteAddress;
                existing.UserAgent = device.UserAgent;
                existing.AcceptLanguage = device.AcceptLanguage;
                existing.LastDestination = device.Destination;
                existing.LastUploadUtc = nowUtc;
                existing.UploadCount += device.FileCount;
            }

            _ = await _dbContext.SaveChangesSurfacingDbExceptionAsync(cancellationToken);

            // Only an insert can take the table past the cap, so only an insert pays for the check.
            if (added is not null)
            {
                await EvictBeyondCapAsync(added.Id, cancellationToken);
            }
        }

        /// <summary>
        /// Deletes the devices that uploaded least recently, keeping <paramref name="savedId"/> and the newest
        /// others up to <see cref="MaxDevices"/> in all.
        /// </summary>
        /// <remarks>
        /// The forgotten device loses only its prefilled folder, which its own cookie still remembers;
        /// <c>logs/uploadSecurity.log</c> keeps the record of who uploaded what. The row key breaks a tie, so
        /// two devices stamped in the same tick are kept or dropped in a fixed order. The device just saved is
        /// never a candidate, whatever the clock says, and a failure here is logged rather than thrown: the
        /// device is already remembered, and the next new device runs the same delete again.
        /// </remarks>
        private async Task EvictBeyondCapAsync(
            int savedId,
            CancellationToken cancellationToken)
        {
            int evicted;

            try
            {
                evicted = await _dbContext.UploadDevices
                    .Where(d => d.Id != savedId)
                    .OrderByDescending(static d => d.LastUploadUtc)
                    .ThenByDescending(static d => d.Id)
                    .Skip(MaxDevices - 1)
                    .TagWith(nameof(UploadDeviceRepository) + "." + nameof(EvictBeyondCapAsync))
                    .ExecuteDeleteAsync(cancellationToken);
            }
            catch (DbException exception)
            {
                LogEvictionFailed(MaxDevices, exception);
                return;
            }

            if (evicted > 0)
            {
                LogDevicesEvicted(evicted, MaxDevices);
            }
        }
    }
}
