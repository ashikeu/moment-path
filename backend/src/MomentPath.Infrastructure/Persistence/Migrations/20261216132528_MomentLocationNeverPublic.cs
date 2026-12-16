using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MomentPath.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Gives a place the standing answer "never put this on Globe" (D-84, option B, S-06).
    /// </summary>
    /// <remarks>
    /// <para>
    /// One additive column with a default of <c>0</c>, so applying it to a deployed database
    /// changes nothing that exists (O-03). Unlike the public-coordinate columns this one is
    /// <strong>not nullable</strong>, and the default is what makes that safe: a place recorded
    /// before this control existed has an owner who never used it, and "may publish" is exactly
    /// what that place was. A nullable column would have left every reader deciding for itself what
    /// a null meant about somebody's privacy.
    /// </para>
    /// <para>
    /// <strong>No backfill in either direction, and the absence is the decision.</strong> Marking
    /// places on a user's behalf would silence Moments they chose to publish; leaving the column
    /// false asserts only what the data already says. The control is the user's, and the first
    /// write to this column on any row is theirs.
    /// </para>
    /// <para>
    /// <strong>Down drops the column and the protection with it.</strong> That is stated rather
    /// than hidden: reverting this migration does not re-publish anything by itself - visibility
    /// lives on the Moments, and marking a place made those private - but it removes the refusal
    /// that stops them being made public again, with no record of which places had asked for it.
    /// </para>
    /// </remarks>
    public partial class MomentLocationNeverPublic : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsNeverPublic",
                table: "MomentLocations",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsNeverPublic",
                table: "MomentLocations");
        }
    }
}
