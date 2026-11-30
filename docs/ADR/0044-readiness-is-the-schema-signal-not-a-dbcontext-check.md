# 0044. Readiness is the schema signal, not an EF `DbContext` check

- **Status:** Accepted
- **Date:** 2026-11-30

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

An ASP.NET Core checklist asked for `AddDbContextCheck()`. The server has no `AddHealthChecks()` registration at all: `/health` and `/admin/health` are liveness answers and `/health/ready` is readiness, three `MapGet` endpoints in `Program.ConfigurePipeline`, each confined to its port by `RequirePortEndpointFilter`. Readiness is 200 only when `IDatabaseReadySignal.IsReady` (the migrations have run) and `LastGoodDlnaOptionsMonitor.IsCurrentValid` (the current `config.json` validates), and 503 with a JSON reason otherwise. Its consumers read the status code only: the image's `HEALTHCHECK` (`curl --fail`), `.github/scripts/smoke-test.sh` (`curl --fail`) and the UI tests' `AdminHost`.

`AddDbContextCheck<TContext>()` runs `Database.CanConnectAsync()` by default. For SQLite that says the file can be opened, not that it has a schema: measured on 2026-11-30 with `Microsoft.EntityFrameworkCore.Sqlite` 9.0.23, the version this repository pins, `CanConnectAsync` answered `false` for a missing file and `true` for a zero-byte file with no table in it.

## Decision

**`AddDbContextCheck` is not added, and readiness stays the hand-written `/health/ready`.**

- The check answers a weaker question than the one already asked. During a first migration, and right after *Recreate database* once the migrations have created the file, the file opens while `DatabaseReadyMiddleware` is still answering 503, so the check would report Healthy for a server that cannot serve anything yet.
- It costs a new package, `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore`, and it would have to go into `DlnaServer.Persistence`, because `DlnaDbContext` is `internal` to it and the Host cannot name it. Every project that references Persistence then needs its `packages.lock.json` refreshed.
- The health-checks framework is not adopted to wrap the existing two conditions either. Its one gain is a response format, and none of the three consumers reads one. The port guard is not what stops it: an endpoint filter does run on a `MapHealthChecks` endpoint (measured on 2026-11-30, ASP.NET Core 8.0.34 - a filter added to it refused the request), so `RequirePortEndpointFilter` would carry over.

## Consequences

- "Add `AddDbContextCheck`" and "use `AddHealthChecks` / `MapHealthChecks`" are false positives unless they come with a consumer that needs the framework's response format, such as an orchestrator that reads health-check JSON.
- A new readiness condition goes into the `/health/ready` delegate, next to the two it has, and keeps `RequirePortEndpointFilter`.
- If the framework is adopted later, the endpoint keeps its `RequirePortEndpointFilter`, and `PortEndpointFilterTest`'s health cases stay as they are.
