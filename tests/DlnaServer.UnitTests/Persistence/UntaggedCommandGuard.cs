using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace DlnaServer.UnitTests.Persistence
{
    /// <summary>
    /// Fails every database command that does not start with a <c>TagWith</c> comment, so a query added
    /// without one breaks the persistence tests that run it.
    /// </summary>
    /// <remarks>
    /// SaveChanges and migrations are exempt because EF Core gives them no way to carry a tag - see
    /// ADR 0041. Commands sent by test code itself are tagged too, or this guard refuses them as well.
    /// </remarks>
    internal sealed class UntaggedCommandGuard : DbCommandInterceptor
    {
        public static UntaggedCommandGuard Instance { get; } = new();

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            Check(command, eventData);

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Check(command, eventData);

            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result)
        {
            Check(command, eventData);

            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Check(command, eventData);

            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<object> ScalarExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result)
        {
            Check(command, eventData);

            return result;
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            Check(command, eventData);

            return ValueTask.FromResult(result);
        }

        private static void Check(DbCommand command, CommandEventData eventData)
        {
            if (eventData.CommandSource is CommandSource.SaveChanges or CommandSource.Migrations
                || command.CommandText.StartsWith("-- ", StringComparison.Ordinal))
            {
                return;
            }

            throw new InvalidOperationException(
                $"Untagged {eventData.CommandSource} command - add .TagWith(nameof(Class) + \".\" + nameof(Method)) "
                + $"before its terminal call (ADR 0041):{Environment.NewLine}{command.CommandText}");
        }
    }
}
