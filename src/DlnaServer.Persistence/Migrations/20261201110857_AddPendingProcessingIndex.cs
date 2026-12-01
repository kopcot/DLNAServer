using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DlnaServer.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPendingProcessingIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Files_PendingProcessing",
                table: "Files",
                column: "CreatedUtc",
                filter: "(NOT (\"IsMetadataSuppressed\") AND (\"MetadataStamp\" <> \"ContentStamp\" OR \"MetadataStamp\" IS NULL) AND \"MetadataFailureCount\" < 3) OR (NOT (\"IsThumbnailSuppressed\") AND (\"ThumbnailStamp\" <> \"ContentStamp\" OR \"ThumbnailStamp\" IS NULL) AND \"ThumbnailFailureCount\" < 3)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Files_PendingProcessing",
                table: "Files");
        }
    }
}
