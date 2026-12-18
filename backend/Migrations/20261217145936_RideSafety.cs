using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Grab.Api.Migrations
{
    /// <inheritdoc />
    public partial class RideSafety : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EmergencyContactName",
                table: "Users",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmergencyContactPhone",
                table: "Users",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AcceptedAt",
                table: "Rides",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ArrivedAt",
                table: "Rides",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancelReason",
                table: "Rides",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CancellationFee",
                table: "Rides",
                type: "decimal(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                table: "Rides",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancelledBy",
                table: "Rides",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CarriedFee",
                table: "Rides",
                type: "decimal(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CarriedToRideId",
                table: "Rides",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FeeStatus",
                table: "Rides",
                type: "nvarchar(12)",
                maxLength: 12,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SafetyAlerts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RideId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReporterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReporterRole = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Latitude = table.Column<double>(type: "float", nullable: true),
                    Longitude = table.Column<double>(type: "float", nullable: true),
                    Accuracy = table.Column<double>(type: "float", nullable: true),
                    Message = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    HandledById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HandledByName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    HandledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SafetyAlerts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SafetyAlerts_Rides_RideId",
                        column: x => x.RideId,
                        principalTable: "Rides",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SafetyAlerts_Users_ReporterId",
                        column: x => x.ReporterId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Rides_CarriedToRideId",
                table: "Rides",
                column: "CarriedToRideId",
                filter: "[CarriedToRideId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Rides_CustomerId_FeeStatus",
                table: "Rides",
                columns: new[] { "CustomerId", "FeeStatus" },
                filter: "[FeeStatus] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SafetyAlerts_ReporterId",
                table: "SafetyAlerts",
                column: "ReporterId");

            migrationBuilder.CreateIndex(
                name: "IX_SafetyAlerts_RideId_ReporterId",
                table: "SafetyAlerts",
                columns: new[] { "RideId", "ReporterId" },
                unique: true,
                filter: "[Status] <> 'Resolved'");

            migrationBuilder.CreateIndex(
                name: "IX_SafetyAlerts_Status_CreatedAt",
                table: "SafetyAlerts",
                columns: new[] { "Status", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SafetyAlerts");

            migrationBuilder.DropIndex(
                name: "IX_Rides_CarriedToRideId",
                table: "Rides");

            migrationBuilder.DropIndex(
                name: "IX_Rides_CustomerId_FeeStatus",
                table: "Rides");

            migrationBuilder.DropColumn(
                name: "EmergencyContactName",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "EmergencyContactPhone",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AcceptedAt",
                table: "Rides");

            migrationBuilder.DropColumn(
                name: "ArrivedAt",
                table: "Rides");

            migrationBuilder.DropColumn(
                name: "CancelReason",
                table: "Rides");

            migrationBuilder.DropColumn(
                name: "CancellationFee",
                table: "Rides");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                table: "Rides");

            migrationBuilder.DropColumn(
                name: "CancelledBy",
                table: "Rides");

            migrationBuilder.DropColumn(
                name: "CarriedFee",
                table: "Rides");

            migrationBuilder.DropColumn(
                name: "CarriedToRideId",
                table: "Rides");

            migrationBuilder.DropColumn(
                name: "FeeStatus",
                table: "Rides");
        }
    }
}
