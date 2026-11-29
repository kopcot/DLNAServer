namespace DlnaServer.Core.Configuration
{
    /// <summary>
    /// Saves edited settings back to <c>config.json</c>.
    /// </summary>
    /// <remarks>
    /// The file is the source of truth, not the running options object: writing it is what makes a change
    /// survive a restart, and the configuration is reloaded from it straight after, so a successful write is
    /// also what applies the change to the running server.
    /// <para>
    /// Not every setting takes effect immediately. <c>FileCache.MaxTotalSizeInMegabytes</c> is fixed for
    /// the life of the cache store and the two ports are read before the host exists, so those need a
    /// restart - which is why the admin UI says so beside them rather than implying otherwise.
    /// </para>
    /// </remarks>
    public interface ISettingsWriter
    {
        /// <summary>
        /// Writes the options to the configuration file, replacing the <c>Dlna</c> section.
        /// </summary>
        /// <remarks>
        /// The previous file is backed up first, so a bad edit is recoverable by hand. Validation is the
        /// caller's job: this writes what it is given.
        /// <para>
        /// The configuration is reloaded before this returns, so the next read of the options already serves
        /// what was saved. A reload that fails does not fail the save - the file is written either way.
        /// </para>
        /// </remarks>
        /// <returns>
        /// True when the file was reloaded and the result validated, so the running server uses the saved settings -
        /// except any an environment variable overrides, which win over the file as they always do. False when the
        /// file was saved but the reload failed or the saved settings did not validate, so the server still runs on
        /// the previous ones.
        /// </returns>
        Task<bool> SaveAsync(DlnaOptions options, CancellationToken cancellationToken = default);
    }
}
