using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MomentPath.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Gives a place somewhere to keep the approximated point Globe may show (A-02).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Three additive nullable columns with no default, so applying this to a deployed database
    /// changes nothing that exists (O-03). Null is the correct state for every row it touches:
    /// none of them has published anything, and a default would hand every place on record a public
    /// point at the equator.
    /// </para>
    /// <para>
    /// <strong>No backfill, and never one.</strong> A point here is derived from the server secret,
    /// so a backfill would publish an approximation of every place the product has ever recorded,
    /// including the private ones - which is the opposite of what the column is for. Places get a
    /// public point when something at them is made public, one at a time.
    /// </para>
    /// <para>
    /// <c>decimal(6,3)</c> rather than the <c>decimal(9,6)</c> A-03 names for the public tier,
    /// because three places is the precision the value actually has and a column that cannot hold a
    /// fourth cannot be made to publish one. See <c>MomentLocationConfiguration</c>.
    /// </para>
    /// </remarks>
    public partial class MomentLocationPublicCoordinate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PublicLatitude",
                table: "MomentLocations",
                type: "decimal(6,3)",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PublicLocationPublishedAt",
                table: "MomentLocations",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PublicLongitude",
                table: "MomentLocations",
                type: "decimal(6,3)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PublicLatitude",
                table: "MomentLocations");

            migrationBuilder.DropColumn(
                name: "PublicLocationPublishedAt",
                table: "MomentLocations");

            migrationBuilder.DropColumn(
                name: "PublicLongitude",
                table: "MomentLocations");
        }
    }
}
