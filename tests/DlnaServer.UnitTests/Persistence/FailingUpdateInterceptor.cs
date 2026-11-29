using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace DlnaServer.UnitTests.Persistence
{
    /// <summary>
    /// Fails every <c>ExecuteUpdate</c> before it reaches the database, standing in for a crash between the
    /// statements of a multi-statement write.
    /// </summary>
    internal sealed class FailingUpdateInterceptor : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            // Matched on the source, not the text: a tagged command starts with its TagWith comment.
            if (eventData.CommandSource == CommandSource.ExecuteUpdate)
            {
                throw new InvalidOperationException("Simulated failure between the delete and the update.");
            }

            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
