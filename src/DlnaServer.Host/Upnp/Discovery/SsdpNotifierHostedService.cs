using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using DlnaServer.Core.Configuration;
using DlnaServer.Upnp.Ssdp;
using Microsoft.Extensions.Options;

namespace DlnaServer.Host.Upnp.Discovery
{
    /// <summary>
    /// Announces the server on the network so renderers can discover it.
    /// </summary>
    /// <remarks>
    /// One socket per interface, seven notification types each, sent to the SSDP multicast group and -
    /// because the reference does and some networks drop multicast - to the limited broadcast address too.
    /// <para>
    /// A send failure does not restart the process. The reference tore the whole host down and rebuilt it
    /// when a datagram failed, which its own logs show happening; a transient network blip should not cost
    /// the server its index and every open stream.
    /// </para>
    /// <para>
    /// The socket and the encoded datagrams are kept across announcements in an
    /// <see cref="SsdpAnnouncementTarget"/> and rebuilt only when the interfaces change; a socket whose send
    /// fails is closed and reopened for the next announcement. The interfaces themselves are re-read on an
    /// address-change event, after a socket fails to open or to send, every five minutes in case an event was
    /// missed, and every interval while none is usable.
    /// </para>
    /// </remarks>
    internal sealed partial class SsdpNotifierHostedService : BackgroundService
    {
        internal const string AliveSubtype = "ssdp:alive";
        internal const string ByebyeSubtype = "ssdp:byebye";
        private const int MulticastTimeToLive = 10;

        private const int MinimumAliveIntervalSeconds = 5;
        private const int DefaultAliveIntervalSeconds = 30;

        // Why an interface re-read ran, for the Debug line that records it.
        private const string RereadForNoInterface = "no usable interface yet";
        private const string RereadForAddressChange = "an address changed, or a socket on one failed";
        private const string RereadForSafetyPoll = "the five-minute check";
        private const string RereadForMissingEvents = "address-change events are unavailable";

        // Enumerating interfaces costs ~25 KB and ~15 ms on Windows, so it waits for an event; this is
        // the bound on how long a missed event can leave a changed address unadvertised.
        private static readonly TimeSpan _safetyRereadInterval = TimeSpan.FromMinutes(5);

        private readonly IUpnpDeviceRegistry _devices;
        private readonly IOptionsMonitor<DlnaOptions> _options;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<SsdpNotifierHostedService> _logger;
        private readonly string _serverSignature;

        // Last interval that was readable. Touched only by the single announce loop, so it needs no
        // synchronisation - see ResolveInterval for why it is kept at all.
        private TimeSpan _interval = TimeSpan.FromSeconds(DefaultAliveIntervalSeconds);

        // Raised on NetworkChange's own thread or by a socket fault, and consumed by the announce loop, hence Interlocked.
        private int _addressChangePending;
        private bool _addressEventsUnavailable;
        private long _lastRereadAt;

        // Touched only by the announce loop and the byebye after it, which never overlap.
        private SsdpAnnouncementTarget[] _targets = [];
        private IReadOnlyList<UpnpDeviceIdentity>? _targetsBuiltFor;

        public SsdpNotifierHostedService(
            IUpnpDeviceRegistry devices,
            IOptionsMonitor<DlnaOptions> options,
            TimeProvider timeProvider,
            ILogger<SsdpNotifierHostedService> logger)
        {
            _devices = devices;
            _options = options;
            _timeProvider = timeProvider;
            _logger = logger;

            _serverSignature = UpnpServerSignature.Create(
                typeof(SsdpNotifierHostedService).Assembly.GetName().Version ?? new Version(1, 0),
                options.CurrentValue.Server.Port);

            // The registry resolved the interfaces when it was built, which counts as the first read.
            _lastRereadAt = timeProvider.GetTimestamp();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Not a return. This used to end the service the first time no interface was found, which on
            // a NAS is routine rather than terminal: the process can start before DHCP hands out a
            // lease, and the server was then unadvertised for the life of the process while looking
            // perfectly healthy - with every res@url falling back to loopback. Re-resolved every interval
            // while none is usable, and on an address change after that, so a late lease and a changed
            // lease both recover on their own.
            if (_devices.Identities.Count == 0)
            {
                LogNoInterfaces();
            }
            else
            {
                LogAdvertisingAll();
            }

            SubscribeToAddressChanges();

            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        RereadInterfacesIfDue();

                        await AnnounceAsync(AliveSubtype, stoppingToken);
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        // Guarded per iteration, not around the loop. Anything escaping here ends
                        // ExecuteAsync, and BackgroundServiceExceptionBehavior.StopHost does not rethrow -
                        // so the server either dies with exit code 0 or, worse, keeps running while never
                        // advertising again and quietly vanishes from every television at the next
                        // max-age. One failed datagram must cost one interval, nothing more.
                        LogAnnounceFailed(exception);
                    }

                    await Task.Delay(ResolveInterval(), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Normal shutdown.
            }
            finally
            {
                try
                {
                    // Tell renderers the server is going away, so it disappears from their lists promptly
                    // instead of lingering until max-age expires.
                    // shutdown must still announce itself even though the stopping token is already set
                    await AnnounceAsync(ByebyeSubtype, CancellationToken.None);
                }
                catch (Exception exception)
                {
                    // In a finally during shutdown: a disposed socket here would replace a clean stop
                    // with an unhandled exception, and the courtesy byebye is not worth that.
                    LogByebyeFailed(exception);
                }

                DisposeTargets();

                // NetworkChange is static, so a handler left behind would keep this stopped host alive.
                if (!_addressEventsUnavailable)
                {
                    NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
                }
            }
        }

        private void LogAdvertisingAll()
        {
            foreach (var identity in _devices.Identities)
            {
                LogAdvertising(identity.Address.ToString(), identity.DeviceId);
            }
        }

        private void SubscribeToAddressChanges()
        {
            try
            {
                NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
            }
            catch (Exception exception)
            {
                // Caught whole: the listener is native per platform, and failing to start one must not cost
                // the server its advertising. Without events, the cadence is the one it had before them.
                _addressEventsUnavailable = true;
                LogAddressEventsUnavailable(exception.Message);
            }
        }

        /// <summary>
        /// Notes that an address changed, for the announce loop to re-read the interfaces on its next pass.
        /// </summary>
        internal void OnNetworkAddressChanged(object? sender, EventArgs e)
        {
            RequestInterfaceReread();
            LogAddressChangeSignalled();
        }

        /// <summary>
        /// Re-reads the interfaces when an event, the safety poll or a missing interface asks for it.
        /// </summary>
        internal void RereadInterfacesIfDue()
        {
            var reason = SelectRereadReason();

            if (reason is null)
            {
                return;
            }

            _lastRereadAt = _timeProvider.GetTimestamp();
            LogInterfacesReread(reason);

            if (_devices.Refresh())
            {
                LogInterfacesChanged(_devices.Identities.Count);
                LogAdvertisingAll();
            }
        }

        private string? SelectRereadReason()
        {
            // Consumed first and unconditionally, so an event is never left pending behind another reason.
            if (Interlocked.Exchange(ref _addressChangePending, 0) == 1)
            {
                return RereadForAddressChange;
            }

            if (_devices.Identities.Count == 0)
            {
                return RereadForNoInterface;
            }

            if (_addressEventsUnavailable)
            {
                return RereadForMissingEvents;
            }

            return _timeProvider.GetElapsedTime(_lastRereadAt) >= _safetyRereadInterval
                ? RereadForSafetyPoll
                : null;
        }

        /// <summary>
        /// The configured announce interval, or the last one that was readable.
        /// </summary>
        /// <remarks>
        /// Reading <c>CurrentValue</c> re-runs <c>DlnaOptionsValidator</c> whenever <c>config.json</c> has
        /// changed, so an operator saving an invalid value from the admin UI makes this throw
        /// <see cref="OptionsValidationException"/> - on a line that used to sit outside any guard, which
        /// stopped announcements permanently. Falling back to the last good interval keeps the server
        /// discoverable while the configuration is broken, which is exactly when an operator needs to
        /// reach the admin UI to fix it.
        /// </remarks>
        private TimeSpan ResolveInterval()
        {
            try
            {
                _interval = TimeSpan.FromSeconds(
                    Math.Max(
                        MinimumAliveIntervalSeconds,
                        _options.CurrentValue.Compatibility.SsdpAliveIntervalInSeconds));
            }
            catch (OptionsValidationException exception)
            {
                LogIntervalUnavailable(exception.Message, _interval.TotalSeconds);
            }

            return _interval;
        }

        private async Task AnnounceAsync(string subtype, CancellationToken cancellationToken)
        {
            _ = PrepareTargets();

            await SendAllAsync(subtype, cancellationToken);
        }

        /// <summary>
        /// Brings the targets in line with the current identities and opens any socket that is missing.
        /// </summary>
        internal IReadOnlyList<SsdpAnnouncementTarget> PrepareTargets()
        {
            var identities = _devices.Identities;

            // The registry replaces its list only when the addresses change, so the reference is the test.
            if (!ReferenceEquals(identities, _targetsBuiltFor))
            {
                DisposeTargets();

                var targets = new SsdpAnnouncementTarget[identities.Count];

                for (var index = 0; index < targets.Length; index++)
                {
                    targets[index] = new SsdpAnnouncementTarget(identities[index], _serverSignature);
                    LogDatagramsEncoded(identities[index].Address, targets[index].DatagramCount);
                }

                _targets = targets;
                _targetsBuiltFor = identities;
            }

            foreach (var target in _targets)
            {
                if (target.Client is not null)
                {
                    continue;
                }

                target.Client = TryCreateClient(target.Identity.Address);

                if (target.Client is not null && target.IsFaulted)
                {
                    LogSocketReopened(target.Identity.Address);
                }
            }

            return _targets;
        }

        /// <summary>
        /// Sends one subtype's datagrams from every target that has a socket.
        /// </summary>
        internal async Task SendAllAsync(string subtype, CancellationToken cancellationToken = default)
        {
            var alsoBroadcast = _options.CurrentValue.Compatibility.AlsoNotifyBroadcastAddress;
            var multicastEndpoint = SsdpAnnouncementTarget.MulticastEndpoint;
            var broadcastEndpoint = SsdpAnnouncementTarget.BroadcastEndpoint;

            foreach (var target in _targets)
            {
                var client = target.Client;

                if (client is null)
                {
                    continue;
                }

                var multicast = target.Datagrams(subtype, multicast: true);
                var broadcast = target.Datagrams(subtype, multicast: false);
                string? failure = null;

                for (var index = 0; index < multicast.Length; index++)
                {
                    // Not ??=, which would skip every send after the first failure instead of attempting it.
                    failure = await SendAsync(client, target, multicast[index], multicastEndpoint, cancellationToken)
                        ?? failure;

                    if (alsoBroadcast)
                    {
                        failure = await SendAsync(client, target, broadcast[index], broadcastEndpoint, cancellationToken)
                            ?? failure;
                    }
                }

                RecordOutcome(target, client, failure);
            }
        }

        // Every datagram is still attempted after one fails: a network that refuses broadcast must not
        // also lose the multicast copies behind it.
        private async ValueTask<string?> SendAsync(
            UdpClient client,
            SsdpAnnouncementTarget target,
            byte[] datagram,
            IPEndPoint destination,
            CancellationToken cancellationToken)
        {
            try
            {
                _ = await client.SendAsync(datagram, destination, cancellationToken);
                return null;
            }
            catch (SocketException exception)
            {
                // Logged and carried on. A failed datagram is a transient network condition, not a
                // reason to stop advertising or to restart the server.
                LogSendFailed(target.Identity.Address, exception.Message);
                return exception.Message;
            }
        }

        private void RecordOutcome(SsdpAnnouncementTarget target, UdpClient client, string? failure)
        {
            if (failure is null)
            {
                if (target.IsFaulted)
                {
                    target.IsFaulted = false;
                    LogSendsRecovered(target.Identity.Address);
                }

                return;
            }

            if (!target.IsFaulted)
            {
                target.IsFaulted = true;
                LogSendsFailing(target.Identity.Address, failure);

                // The first failure of a streak may be an address that went away, so re-read without waiting for an
                // event that may never come. Once per streak: a network that always refuses the broadcast copy
                // must not re-enumerate the interfaces on every announcement.
                RequestInterfaceReread();
            }

            // A long-lived socket can be left unusable by the failure, so the next announcement gets a fresh one.
            client.Dispose();
            target.Client = null;
        }

        private void RequestInterfaceReread()
        {
            _ = Interlocked.Exchange(ref _addressChangePending, 1);
        }

        private void DisposeTargets()
        {
            foreach (var target in _targets)
            {
                target.Client?.Dispose();
                target.Client = null;
            }

            _targets = [];
            _targetsBuiltFor = null;
        }

        private UdpClient? TryCreateClient(IPAddress address)
        {
            UdpClient? client = null;

            try
            {
                client = new UdpClient(AddressFamily.InterNetwork);

                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                client.ExclusiveAddressUse = false;
                client.Client.Bind(new IPEndPoint(address, port: 0));
                client.Ttl = MulticastTimeToLive;
                client.EnableBroadcast = true;
                client.Client.SetSocketOption(
                    SocketOptionLevel.IP,
                    SocketOptionName.MulticastTimeToLive,
                    MulticastTimeToLive);

                return client;
            }
            catch (SocketException exception)
            {
                // The handle would otherwise wait for the finalizer, once per pass while the address stays unbindable.
                client?.Dispose();

                // An address that cannot be bound is usually one that has just gone: re-read before the next pass,
                // which is no more often than the interfaces were read before events were used.
                LogSocketFailed(address.ToString(), exception.Message);
                RequestInterfaceReread();
                return null;
            }
        }
    }
}
