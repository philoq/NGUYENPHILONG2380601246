using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelPlannerAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerInfoToBooking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DepositPercentage",
                table: "Properties",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsFreeCancellation",
                table: "Properties",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "CustomerEmail",
                table: "AccommodationBookings",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerName",
                table: "AccommodationBookings",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerPhone",
                table: "AccommodationBookings",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DepositAmount",
                table: "AccommodationBookings",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DepositPercentage",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "IsFreeCancellation",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "CustomerEmail",
                table: "AccommodationBookings");

            migrationBuilder.DropColumn(
                name: "CustomerName",
                table: "AccommodationBookings");

            migrationBuilder.DropColumn(
                name: "CustomerPhone",
                table: "AccommodationBookings");

            migrationBuilder.DropColumn(
                name: "DepositAmount",
                table: "AccommodationBookings");
        }
    }
}
