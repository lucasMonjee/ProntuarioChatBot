using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProntuarioChatBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IntegrativeTherapiesForm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Complaints",
                table: "Appointments",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DiscomfortAfter",
                table: "Appointments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DiscomfortBefore",
                table: "Appointments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Technique",
                table: "Appointments",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Therapy",
                table: "Appointments",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "StaffOnly",
                table: "AnamnesisCategories",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Complaints",
                table: "Appointments");

            migrationBuilder.DropColumn(
                name: "DiscomfortAfter",
                table: "Appointments");

            migrationBuilder.DropColumn(
                name: "DiscomfortBefore",
                table: "Appointments");

            migrationBuilder.DropColumn(
                name: "Technique",
                table: "Appointments");

            migrationBuilder.DropColumn(
                name: "Therapy",
                table: "Appointments");

            migrationBuilder.DropColumn(
                name: "StaffOnly",
                table: "AnamnesisCategories");
        }
    }
}
