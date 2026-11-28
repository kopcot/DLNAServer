namespace DlnaServer.Core.Hosting
{
    /// <summary>
    /// Lets the next library scan remove past the mass-removal limit, once.
    /// </summary>
    /// <remarks>
    /// Reconciliation holds back a scan's removals under a source folder when they would take more than a
    /// quarter of its indexed rows and at least 200 of them, because that shape is far more often a
    /// failed mount than a real deletion. When the files really are gone, this is how an operator says so.
    /// <para>
    /// One-shot and in memory only: a restart disarms it. The next scan that reaches the removal check
    /// consumes it whether or not anything would have been held back, so an override armed and then not
    /// needed cannot sit for days and wave through a later, real incident unnoticed.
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
        /// Disarms the override and reports whether it had been armed.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> for exactly one caller after each <see cref="Arm"/>, however many
        /// callers race for it.
        /// </returns>
        bool TryConsume();
    }
}
