using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MomentPath.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TrackingSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Journeys",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientJourneyId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ProfileName = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    State = table.Column<int>(type: "int", nullable: false),
                    PointCount = table.Column<int>(type: "int", nullable: false),
                    AcceptedPointCount = table.Column<int>(type: "int", nullable: false),
                    GapCount = table.Column<int>(type: "int", nullable: false),
                    DistanceMeters = table.Column<double>(type: "float", nullable: false),
                    LastAcceptedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastAcceptedLatitude = table.Column<double>(type: "float", nullable: true),
                    LastAcceptedLongitude = table.Column<double>(type: "float", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Journeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Journeys_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RawLocationPoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    JourneyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientPointId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Latitude = table.Column<double>(type: "float", nullable: false),
                    Longitude = table.Column<double>(type: "float", nullable: false),
                    AccuracyMeters = table.Column<double>(type: "float", nullable: false),
                    AltitudeMeters = table.Column<double>(type: "float", nullable: true),
                    SpeedMetersPerSecond = table.Column<double>(type: "float", nullable: true),
                    HeadingDegrees = table.Column<double>(type: "float", nullable: true),
                    IsMocked = table.Column<bool>(type: "bit", nullable: false),
                    ExclusionReason = table.Column<int>(type: "int", nullable: true),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RawLocationPoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RawLocationPoints_Journeys_JourneyId",
                        column: x => x.JourneyId,
                        principalTable: "Journeys",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TrackingGaps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    JourneyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientGapId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Reason = table.Column<int>(type: "int", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrackingGaps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TrackingGaps_Journeys_JourneyId",
                        column: x => x.JourneyId,
                        principalTable: "Journeys",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Journeys_UserId_StartedAt",
                table: "Journeys",
                columns: new[] { "UserId", "StartedAt" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "UX_Journeys_UserId_ClientJourneyId",
                table: "Journeys",
                columns: new[] { "UserId", "ClientJourneyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RawLocationPoints_JourneyId_RecordedAt",
                table: "RawLocationPoints",
                columns: new[] { "JourneyId", "RecordedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RawLocationPoints_UserId",
                table: "RawLocationPoints",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "UX_RawLocationPoints_UserId_ClientPointId",
                table: "RawLocationPoints",
                columns: new[] { "UserId", "ClientPointId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrackingGaps_JourneyId_StartedAt",
                table: "TrackingGaps",
                columns: new[] { "JourneyId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TrackingGaps_UserId",
                table: "TrackingGaps",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "UX_TrackingGaps_UserId_ClientGapId",
                table: "TrackingGaps",
                columns: new[] { "UserId", "ClientGapId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RawLocationPoints");

            migrationBuilder.DropTable(
                name: "TrackingGaps");

            migrationBuilder.DropTable(
                name: "Journeys");
        }
    }
}
