# 0041. Database commands are tagged with the class and method that send them

- **Status:** Accepted
- **Date:** 2026-11-29

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

The maintainer asked on 2026-11-29 that every database query carry `.TagWith()` "so it will be easier to handle debugging". A failed command is logged with its full text (`Microsoft.EntityFrameworkCore.Database.Command`, Error) and a slow one lands in `logs/slowQuery.log`, but neither said which part of the server sent it: the SQL of a Browse page and of a search look alike. All SQL lives in `DlnaServer.Persistence`, and at `ee28e4c` it was sent from 116 call sites. EF Core 9 can tag a LINQ query, an `ExecuteUpdate` and an `ExecuteDelete`; it has no tag API for `SaveChanges`, transactions or migrations. How the work was done is in [history.md](../history.md) section 6zl.

## Decision

**Every LINQ query, `ExecuteUpdate` and `ExecuteDelete` carries `.TagWith(nameof(Class) + "." + nameof(Method))`, placed immediately before its terminal call.** EF writes it as the command's first line, `-- MediaFileRepository.GetByPathAsync`.

- **The tag names the method that holds the terminal call** - the public repository method, or the private helper that executes, such as `ResolveScopeAsync`. A method running two queries tags both with the same text; the SQL tells them apart. Where a private helper serves several public methods with SQL that differs only in a parameter - `RequeueMetadataAsync`, the private `ClearThumbnailsAsync`, `ResolveScopeAsync` - the tag names the helper and cannot say which caller sent it; that is accepted, and passing the caller's name in as a parameter is the refinement if it is ever needed.
- **The shared query builders are never tagged** - `ProjectFiles`, `ProjectDirectories`, `ExcludeHidden*`, `HiddenPathQuery` and `SubtitleRepository.Project`, and since 2026-11-30 `FilterFiles` and `OrderFolderFiles` ([0043](0043-browse-reads-a-slimmer-file-record.md)). EF writes every `TagWith` in a chain as its own line, so a tagged builder would put a second line on every caller.
- **`nameof`, not a literal and not `TagWithCallSite()`.** A literal goes stale on a rename. `TagWithCallSite()` writes the build machine's absolute source path and a line number into the NAS logs, says nothing about the method, and changes whenever a line is added above the query. A concatenation of `nameof`s is a compile-time constant and allocates nothing.
- **Raw SQL carries the same text as a comment line inside the string**: the three `ExecuteSqlRawAsync` statements in `IndexMaintenance` start with `-- IndexMaintenance.OptimizeAsync`, `.ReleaseMemoryAsync` and `.TryVacuumAsync`. SQLite accepts the comment before `PRAGMA` and `VACUUM`.
- **These are excluded, and stay untagged:**
    - `SaveChanges` and the `SaveChangesSurfacingDbExceptionAsync` wrapper - 15 call sites plus the wrapper. EF has no API for it, and the `INSERT`/`UPDATE`/`DELETE` it writes names its table; a failure carries a stack trace naming the repository method.
    - `BeginTransactionAsync` - 5 sites.
    - `MigrateAsync` and `GetPendingMigrationsAsync` - EF generates that SQL.
    - The raw ADO.NET PRAGMAs: `PRAGMA quick_check` on `DatabaseInitializer.IsUsable`'s own probe connection, and the per-connection PRAGMA script in `SqlitePragmaInterceptor`. Neither EF's interceptors nor its logs ever see them, so a comment would be read by no one.
- **No interceptor rewrites command text to tag the excluded commands.** Prepending `-- SaveChanges` adds nothing the table name does not say, and a production interceptor that changes command text contradicts the `*Interceptor` naming rule in [architecture.md](../architecture.md) ("Observes commands; never changes results"). An ambient `AsyncLocal` tag set by each method was rejected for the same 15 sites, as machinery for its own sake.
- **Enforced by a test-only guard.** `UntaggedCommandGuard` sits on every unit-test database context (`SqliteTestDatabase`, and `DatabaseInitializerTest`'s own) and, since 2026-11-29 (history section 6zm), on the integration tests' through `AddGuardedDlnaPersistence`, and throws on any command that does not start with `-- `, unless its `CommandSource` is `SaveChanges` or `Migrations`. It throws its own exception type, so no test expecting a production exception can swallow it, and its message names the fix for a LINQ query, for raw SQL and for test code. Test code's own reads are tagged `test` for it. `QueryTagTest` pins the exact first line for a read, an `ExecuteUpdate`, a raw PRAGMA and an `ExecuteDelete`.
- **No new setting and no new log event.** Seeing every command as it runs is the existing `Logging:LogLevel` override for `Microsoft.EntityFrameworkCore.Database.Command`, described in [troubleshooting.md](../troubleshooting.md).

## Consequences

- **"`SaveChanges`, a transaction, a migration or a connection PRAGMA is untagged" is a false positive.** So is "the shared query builder should carry the tag".
- **A new query without a tag fails the persistence unit tests or integration tests that run it**, with the untagged SQL in the message. A query that no test runs is not caught, and neither is one a test reaches only through a hosted service's loop whose catch-all logs and absorbs the failure - the test then fails on its own assertion, not on the guard's message.
- **A tag costs 30 to 50 of the 400 characters `SlowQueryInterceptor` keeps of a slow command**, and it is the part that says where to look. *(8,000 characters since 2026-12-19, history section 6zzk.)*
- A test helper that recognises a command by its text has to allow for the tag line: `FailingUpdateInterceptor` matches `CommandSource.ExecuteUpdate` for that reason ([decisions.md](../decisions.md) section 7, "Test traps found the hard way").
