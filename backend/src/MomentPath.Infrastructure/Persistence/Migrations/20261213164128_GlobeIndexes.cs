using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MomentPath.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The two indexes Globe's bounding-box query needs, added once the query existed (A-04).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both filtered, and the filters are most of the value. The overwhelming majority of Moments
    /// are private and the majority of places have never published, so an unfiltered pair of
    /// indexes would be mostly rows the public surface can never return - paid for on every write
    /// to either table.
    /// </para>
    /// <para>
    /// Indexes only: no column changes, nothing to backfill, and nothing a running application
    /// would notice beyond the writes getting marginally more expensive (O-03). On a large table
    /// these would want <c>ONLINE = ON</c>, which SQL Server Developer and Enterprise support and
    /// Express does not; at this size the build is instant either way, and the note is here so the
    /// question is asked before this runs anywhere real.
    /// </para>
    /// <para>
    /// Still no <c>geography</c> column and no spatial index. A rectangle over two decimal columns
    /// is a range seek, which these serve. Geography earns its place when the query stops being a
    /// rectangle - a radius, or a true distance ordering - and not before.
    /// </para>
    /// </remarks>
    public partial class GlobeIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Moments_Visibility_CapturedAt",
                table: "Moments",
                columns: new[] { "Visibility", "CapturedAt" },
                descending: new[] { false, true },
                filter: "[Visibility] = 3");

            migrationBuilder.CreateIndex(
                name: "IX_MomentLocations_PublicLatitude_PublicLongitude",
                table: "MomentLocations",
                columns: new[] { "PublicLatitude", "PublicLongitude" },
                filter: "[PublicLatitude] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Moments_Visibility_CapturedAt",
                table: "Moments");

            migrationBuilder.DropIndex(
                name: "IX_MomentLocations_PublicLatitude_PublicLongitude",
                table: "MomentLocations");
        }
    }
}
