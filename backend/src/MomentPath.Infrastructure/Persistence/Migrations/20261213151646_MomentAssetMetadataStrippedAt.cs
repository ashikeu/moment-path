using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MomentPath.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Adds the stamp that says whether a stored file has ever been through the stripper (I-37).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nullable with no default, and the null carries the meaning: every row that exists when this
    /// runs was written before stripping did, so every one of them still has its metadata inside
    /// the file - GPS tags included - and none of them may claim otherwise. A default would have
    /// marked the entire backlog as clean in one statement.
    /// </para>
    /// <para>
    /// The index is filtered to the nulls because the only query that reads this column is "what is
    /// still outstanding?". Filtered, it holds just the backlog and shrinks to nothing as the pass
    /// works through it, instead of being an index over a column that is non-null on every row in
    /// the product for ever afterwards.
    /// </para>
    /// <para>
    /// The pass itself is <c>MediaMaintenanceService</c> and runs outside any migration, for the
    /// reason the previous migration already gave: a migration should not be reading and rewriting
    /// megabytes of media inside a transaction.
    /// </para>
    /// </remarks>
    public partial class MomentAssetMetadataStrippedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "MetadataStrippedAt",
                table: "MomentAssets",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MomentAssets_MetadataStrippedAt",
                table: "MomentAssets",
                column: "MetadataStrippedAt",
                filter: "[MetadataStrippedAt] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MomentAssets_MetadataStrippedAt",
                table: "MomentAssets");

            migrationBuilder.DropColumn(
                name: "MetadataStrippedAt",
                table: "MomentAssets");
        }
    }
}
