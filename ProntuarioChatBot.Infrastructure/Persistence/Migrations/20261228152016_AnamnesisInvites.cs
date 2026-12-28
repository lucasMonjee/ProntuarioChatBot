using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProntuarioChatBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AnamnesisInvites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AnamnesisInvites",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PatientId = table.Column<Guid>(type: "uuid", nullable: false),
                    FormId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FillingId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConsentVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnamnesisInvites", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AnamnesisInvites_AnamnesisFillings_FillingId",
                        column: x => x.FillingId,
                        principalTable: "AnamnesisFillings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_AnamnesisInvites_AnamnesisForms_FormId",
                        column: x => x.FormId,
                        principalTable: "AnamnesisForms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AnamnesisInvites_Patients_PatientId",
                        column: x => x.PatientId,
                        principalTable: "Patients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AnamnesisInvites_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AnamnesisInvites_CreatedByUserId",
                table: "AnamnesisInvites",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AnamnesisInvites_FillingId",
                table: "AnamnesisInvites",
                column: "FillingId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AnamnesisInvites_FormId",
                table: "AnamnesisInvites",
                column: "FormId");

            migrationBuilder.CreateIndex(
                name: "IX_AnamnesisInvites_PatientId_CreatedAt",
                table: "AnamnesisInvites",
                columns: new[] { "PatientId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AnamnesisInvites_TokenHash",
                table: "AnamnesisInvites",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AnamnesisInvites");
        }
    }
}
