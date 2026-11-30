# 0047. No lazy-loaded feature modules

- **Status:** Accepted
- **Date:** 2026-11-30

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

An ASP.NET Core checklist asked for lazy-loaded feature modules. The term comes from SPA frameworks and Blazor WebAssembly, where an assembly or a route bundle is downloaded the first time it is needed. Blazor Server has no equivalent: components run in the server process, and the browser downloads the framework script, never component code. `LazyAssemblyLoader` belongs to Blazor WebAssembly. The server is one executable; `DlnaServer.Host` references every project, so all of them load into one process.

What can usefully be deferred is already deferred, each case for its own reason:

- **Uploading** is created at startup or not at all. With `Upload.Enabled` off, `DisabledUploadConvention` removes the endpoint (`Program.BuildApplication`).
- **ffmpeg** is resolved on the first need, and `IMediaCapabilities.IsVideoProcessingAvailable` is `null` until then (`FFmpegProvisioner`). The download path ships off.
- **Database work** in the background services waits on `IDatabaseReadySignal`, and HTTP requests wait in `DatabaseReadyMiddleware`.
- **Admin listings** page their data ([ADR 0010](0010-admin-listings-page-the-data.md)), virtualise where the layout allows it (`FolderList`, *File cache*), and load preview images with `loading="lazy"` (`MediaTile`).
- **The byte cache** de-duplicates reads in flight with `Lazy<Task<...>>` (`ServedFileCache`).

## Decision

**No module system, deferred DI registration or lazy assembly loading is introduced.** A feature that should cost nothing when it is off is gated the way uploading is: read once at startup and not registered at all, with the need for a restart said on its settings page.

## Consequences

- "Lazy-load feature modules" is a false positive for this application model.
- The memory budget (section 3 of [decisions.md](../decisions.md)) is reached by sizing caches and native settings, not by deferring assembly loads. Assemblies are a small fixed part of the working set, and no measurement has pointed at them.
