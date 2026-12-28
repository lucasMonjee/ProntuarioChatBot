using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProntuarioChatBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UserTourSeen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "TourSeenAt",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TourSeenAt",
                table: "Users");
        }
    }
}
