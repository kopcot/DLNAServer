using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DlnaServer.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DropLanguageIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SubtitleStreams_Language",
                table: "SubtitleStreams");

            migrationBuilder.DropIndex(
                name: "IX_AudioStreams_Language",
                table: "AudioStreams");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_SubtitleStreams_Language",
                table: "SubtitleStreams",
                column: "Language");

            migrationBuilder.CreateIndex(
                name: "IX_AudioStreams_Language",
                table: "AudioStreams",
                column: "Language");
        }
    }
}
