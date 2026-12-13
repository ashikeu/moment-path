using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MomentPath.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Adds the orientation an asset's pixels need, which stripping its metadata takes away (M-06).
    /// </summary>
    /// <remarks>
    /// The default is 1 - "no rotation" in EXIF's own numbering - rather than 0, which is not an
    /// orientation at all. That matters for the rows that already exist: every one of them is a
    /// photograph stored before stripping existed, so it still has its EXIF inside it and its real
    /// orientation is in there rather than in this column. Those files need a one-off pass that
    /// strips them and writes the orientation it finds; until that runs, a photograph captured
    /// before this migration may display rotated. The pass is not part of this migration because a
    /// migration should not be reading and rewriting megabytes of media inside a transaction.
    /// </remarks>
    public partial class MomentAssetOrientation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Orientation",
                table: "MomentAssets",
                type: "int",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Orientation",
                table: "MomentAssets");
        }
    }
}
