namespace DlnaServer.Core.Hosting
{
    /// <summary>
    /// Lets the next library scan remove past the removal limit, once.
    /// </summary>
    /// <remarks>
    /// Reconciliation holds back a scan's removals under a source folder - or among the rows outside every
    /// source folder, which count as one more group - when they would take more than a quarter of that
    /// group's indexed rows and at least 200 of them, because that shape is far more often a failed mount,
    /// or a source folder taken out of the settings, than a real deletion. When the files really are gone, this is how an operator says so.
    /// <para>
    /// One-shot and in memory only: a restart disarms it. The next scan to START after it was armed takes
    /// it, whatever that scan then finds: one stopped before the removal check - a source folder unusable,
    /// a halt, a cancellation - spends it unused and logs that, and one that finds nothing over the limit
    /// spends it too. So an override armed during an outage, or armed and then not needed, cannot sit for
    /// days and wave through a later, real incident unnoticed.
    /// </para>
    /// <para>
    /// In Core, beside <see cref="ILibraryScanSignal"/>, so the admin UI can reach it as well as the
    /// host's management endpoint.
    /// </para>
    /// </remarks>
    public interface IDeletionBreakerOverride
    {
        /// <summary>
        /// Arms the override. Arming an armed override changes nothing - it is still consumed once.
        /// </summary>
        void Arm();

        /// <summary>
        /// Disarms the override and reports whether it had been armed. Called once at the start of every scan.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> for exactly one caller after each <see cref="Arm"/>, however many
        /// callers race for it.
        /// </returns>
        bool TryConsume();
    }
}
