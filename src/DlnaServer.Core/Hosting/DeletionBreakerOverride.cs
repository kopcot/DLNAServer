namespace DlnaServer.Core.Hosting
{
    /// <inheritdoc cref="IDeletionBreakerOverride"/>
    /// <remarks>
    /// One <see cref="Interlocked.Exchange(ref int, int)"/> per call, the same shape as
    /// <see cref="DatabaseResetSignal"/>. Reading the flag and then clearing it would be a race: two scans
    /// could both read it armed and both remove past the limit.
    /// </remarks>
    public sealed class DeletionBreakerOverride : IDeletionBreakerOverride
    {
        private int _armed;

        public void Arm()
        {
            _ = Interlocked.Exchange(ref _armed, 1);
        }

        public bool TryConsume()
        {
            return Interlocked.Exchange(ref _armed, 0) == 1;
        }
    }
}
