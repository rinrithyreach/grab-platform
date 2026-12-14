using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Grab.Api.Migrations
{
    /// <inheritdoc />
    public partial class FoodHandoffAndScheduledRides : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ScheduledFor",
                table: "Rides",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "PickupLatitude",
                table: "Merchants",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "PickupLongitude",
                table: "Merchants",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "DeliveryLatitude",
                table: "MerchantOrders",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "DeliveryLongitude",
                table: "MerchantOrders",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryPin",
                table: "MerchantOrders",
                type: "nvarchar(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "DistanceKm",
                table: "MerchantOrders",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EstimatedDeliveryAt",
                table: "MerchantOrders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EstimatedReadyAt",
                table: "MerchantOrders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Expired",
                table: "MerchantOrders",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReadyAt",
                table: "MerchantOrders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeliveryProof",
                table: "MerchantImages",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_MerchantOrders_Status_CreatedAt",
                table: "MerchantOrders",
                columns: new[] { "Status", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MerchantOrders_Status_CreatedAt",
                table: "MerchantOrders");

            migrationBuilder.DropColumn(
                name: "ScheduledFor",
                table: "Rides");

            migrationBuilder.DropColumn(
                name: "PickupLatitude",
                table: "Merchants");

            migrationBuilder.DropColumn(
                name: "PickupLongitude",
                table: "Merchants");

            migrationBuilder.DropColumn(
                name: "DeliveryLatitude",
                table: "MerchantOrders");

            migrationBuilder.DropColumn(
                name: "DeliveryLongitude",
                table: "MerchantOrders");

            migrationBuilder.DropColumn(
                name: "DeliveryPin",
                table: "MerchantOrders");

            migrationBuilder.DropColumn(
                name: "DistanceKm",
                table: "MerchantOrders");

            migrationBuilder.DropColumn(
                name: "EstimatedDeliveryAt",
                table: "MerchantOrders");

            migrationBuilder.DropColumn(
                name: "EstimatedReadyAt",
                table: "MerchantOrders");

            migrationBuilder.DropColumn(
                name: "Expired",
                table: "MerchantOrders");

            migrationBuilder.DropColumn(
                name: "ReadyAt",
                table: "MerchantOrders");

            migrationBuilder.DropColumn(
                name: "IsDeliveryProof",
                table: "MerchantImages");
        }
    }
}
