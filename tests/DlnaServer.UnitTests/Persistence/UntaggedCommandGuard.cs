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
    /// <para>
    /// One <see cref="CommandInitialized"/> override covers every way a command is executed - reader,
    /// non-query and scalar, sync and async - because EF raises it once the text is set and before any of
    /// them runs. Compiled into the integration tests as well, as a linked file.
    /// </para>
    /// </remarks>
    internal sealed class UntaggedCommandGuard : DbCommandInterceptor
    {
        public static UntaggedCommandGuard Instance { get; } = new();

        public override DbCommand CommandInitialized(CommandEndEventData eventData, DbCommand result)
        {
            if (eventData.CommandSource is CommandSource.SaveChanges or CommandSource.Migrations
                || result.CommandText.StartsWith("-- ", StringComparison.Ordinal))
            {
                return result;
            }

            var fix = eventData.CommandSource == CommandSource.ExecuteSqlRaw
                ? "start the SQL with a \"-- Class.Method\" line"
                : "add .TagWith(nameof(Class) + \".\" + nameof(Method)) before its terminal call";

            throw new UntaggedCommandException(
                $"Untagged {eventData.CommandSource} command - {fix}; a query test code sends itself is "
                + $"tagged .TagWith(\"test\") (ADR 0041):{Environment.NewLine}{result.CommandText}");
        }

        /// <summary>
        /// The guard's own exception type, so no test expecting a production exception can catch it.
        /// </summary>
        /// <remarks>
        /// It threw <see cref="InvalidOperationException"/>, which three repository tests expect from a
        /// failed write: an untagged query in that path then turned their failure into a pass.
        /// </remarks>
        private sealed class UntaggedCommandException : Exception
        {
            public UntaggedCommandException(string message)
                : base(message)
            {
            }
        }
    }
}
