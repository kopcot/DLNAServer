using System.Net;

namespace DlnaServer.Host.Upnp.Discovery
{
    internal sealed partial class SsdpNotifierHostedService
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "Advertising on {Address} as device {DeviceId}")]
        private partial void LogAdvertising(string address, Guid deviceId);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "No usable network interface was found, so nothing is being advertised yet. The "
                + "interfaces are re-read every announce interval, so a lease that arrives late is picked "
                + "up on its own - this is not permanent.")]
        private partial void LogNoInterfaces();

        [LoggerMessage(
            EventId = 8,
            Level = LogLevel.Information,
            Message = "Network interfaces changed; now advertising on {InterfaceCount}. A DHCP lease that "
                + "changes leaves the previous address unbindable, which used to silence announcements "
                + "for the life of the process.")]
        private partial void LogInterfacesChanged(int interfaceCount);

        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Debug,
            Message = "SSDP announcement from {Address} failed ({Reason})")]
        private partial void LogSendFailed(IPAddress address, string reason);

        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Warning,
            Message = "Could not open an SSDP socket on {Address} ({Reason})")]
        private partial void LogSocketFailed(string address, string reason);

        [LoggerMessage(
            EventId = 5,
            Level = LogLevel.Warning,
            Message = "The shutdown byebye announcement failed; renderers will drop the server when "
                + "its advertised max-age expires")]
        private partial void LogByebyeFailed(Exception exception);

        [LoggerMessage(
            EventId = 6,
            Level = LogLevel.Warning,
            Message = "An SSDP alive announcement failed; the next one runs after the usual interval")]
        private partial void LogAnnounceFailed(Exception exception);

        [LoggerMessage(
            EventId = 7,
            Level = LogLevel.Warning,
            Message = "The announce interval could not be read because the configuration is invalid "
                + "({Reason}); keeping the last good value of {IntervalSeconds}s so the server stays "
                + "discoverable while it is fixed")]
        private partial void LogIntervalUnavailable(string reason, double intervalSeconds);

        [LoggerMessage(
            EventId = 9,
            Level = LogLevel.Warning,
            Message = "SSDP announcements from {Address} are failing ({Reason}); the socket is closed and "
                + "reopened for the next announcement. Logged once until they succeed again.")]
        private partial void LogSendsFailing(IPAddress address, string reason);

        [LoggerMessage(
            EventId = 10,
            Level = LogLevel.Information,
            Message = "SSDP announcements from {Address} are succeeding again")]
        private partial void LogSendsRecovered(IPAddress address);

        [LoggerMessage(
            EventId = 11,
            Level = LogLevel.Debug,
            Message = "Reopened the SSDP socket on {Address} after a failed announcement")]
        private partial void LogSocketReopened(IPAddress address);

        [LoggerMessage(
            EventId = 12,
            Level = LogLevel.Debug,
            Message = "Encoded {DatagramCount} SSDP announcement datagrams for {Address}; they are reused until "
                + "the interfaces change")]
        private partial void LogDatagramsEncoded(IPAddress address, int datagramCount);

        [LoggerMessage(
            EventId = 13,
            Level = LogLevel.Debug,
            Message = "Re-reading the network interfaces: {Reason}")]
        private partial void LogInterfacesReread(string reason);

        [LoggerMessage(
            EventId = 14,
            Level = LogLevel.Debug,
            Message = "A network address changed; the interfaces are re-read before the next announcement")]
        private partial void LogAddressChangeSignalled();

        [LoggerMessage(
            EventId = 15,
            Level = LogLevel.Warning,
            Message = "Network address-change events are unavailable ({Reason}); the interfaces are re-read "
                + "every announce interval instead")]
        private partial void LogAddressEventsUnavailable(string reason);
    }
}
