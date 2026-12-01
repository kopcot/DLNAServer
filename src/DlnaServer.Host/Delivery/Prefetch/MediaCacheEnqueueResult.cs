namespace DlnaServer.Host.Delivery.Prefetch
{
    /// <summary>
    /// What <see cref="IMediaCacheBacklog.Enqueue"/> did with a request.
    /// </summary>
    public enum MediaCacheEnqueueResult
    {
        /// <summary>Added; the drain will read it.</summary>
        Queued = 1,

        /// <summary>Refused because the same path is already waiting - a later, different path may still fit.</summary>
        AlreadyWaiting = 2,

        /// <summary>Refused because previews hold every slot they may; no other preview fits until one drains.</summary>
        PreviewSlotsFull = 3,

        /// <summary>Refused because the backlog holds as many requests as it may; nothing else fits until one drains.</summary>
        BacklogFull = 4,
    }
}
