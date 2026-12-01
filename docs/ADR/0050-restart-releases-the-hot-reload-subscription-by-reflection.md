# 0050. A stopped host releases ASP.NET Core's hot-reload subscription by reflection, until .NET 10

- **Status:** Accepted
- **Date:** 2026-12-01

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

Every in-process restart (*Restart server*, *Recreate database*, `POST /manage/restart`) builds a new host in the same process. In ASP.NET Core 8, `RazorComponentEndpointDataSource` subscribes to the static, internal `HotReloadService.ClearCacheEvent` in its constructor and never unsubscribes. The static event therefore kept every previous host reachable, with its root service provider and the served-bytes cache in it, for the life of the process. Measured on 2026-12-01, the managed heap grew by about 1.7 MB per restart with nothing cached, and stayed flat once the fix was in.

The subscription does not depend on `MetadataUpdater.IsSupported`, so a deployed server leaks as much as one under a debugger. The same subscription is in `dotnet/aspnetcore` release/9.0 and is gone in release/10.0. Nothing public removes the handler, and no switch prevents it. Exiting the process instead of restarting in place would change what an operator gets, and the native NAS deployment has no supervisor to start it again. How it was found and measured is in [history.md](../history.md) section 6zx.

## Decision

**When a host stops, the server sets the event's backing field to `null` by reflection** (`Program.ReleaseHotReloadSubscription`). It is registered on that host's own `ApplicationStopped` by `Program.RegisterHotReloadRelease`, called from `BuildApplication`. That point is after the host has stopped, before it is disposed, so the log line still reaches `app.log`, and before the restart loop builds the next host. The release must not move after `RunAsync`, which disposes the host and its file sink before it returns, and must not move into the next host's build.

The whole field is cleared, not one handler at a time. That is safe because the event is internal to `Microsoft.AspNetCore.Components.Endpoints`, its only subscriber is the data source, and a deployed server does not use hot reload. Each outcome is logged by `DlnaServer.Host`: EventId 2 (Information) with the number of handlers released, EventId 3 (Information) when the event is already empty, and EventId 4 (Warning) when the type or field is missing. A missing field leaves the leak in place rather than failing the restart.

**On the move to .NET 10, delete the workaround and mark this ADR `Deprecated`.** Delete `ReleaseHotReloadSubscription`, `RegisterHotReloadRelease` and its call, EventIds 2 to 4, and the test method `RestartReleasesHostTest.RegisterHotReloadRelease_WhenTheLifetimeReportsStopped_LetsTheContainerBeCollected`, which drives the release directly. Keep the fixture's other test, `BuildApplication_StartedStoppedAndDisposed_LetsItsServedFileCacheBeCollected`, which builds the real Host through `BuildApplication`, starts, stops and disposes it, and expects its served-bytes cache to be collected. With no subscription left to release it should pass on its own, and it then guards against the next leak of the same kind.

## Consequences

- "Reflection into framework internals" is a false positive while this ADR is Accepted. Re-check the field name on every .NET servicing update. `RestartReleasesHostTest` turns red if a servicing release moves it, and EventId 4 says so in the log.
- EventId 3 in a log means the framework no longer subscribes, so the workaround is ready to be deleted.
- The release clears subscriptions process-wide. A test that maps Razor components while another test releases would lose its own subscription, which is why `RestartReleasesHostTest` is `[NonParallelizable]`.
- The working set still grew from about 147 to 174 MB over eight restarts with the fix in, while the managed heap stayed flat. That part is native and not explained by this decision. It is recorded as open work in section 7b of [decisions.md](../decisions.md).
