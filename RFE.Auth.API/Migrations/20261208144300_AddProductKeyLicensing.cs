using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RFE.Auth.API.Migrations
{
    /// <inheritdoc />
    public partial class AddProductKeyLicensing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppLicenses",
                schema: "AUTH",
                columns: table => new
                {
                    LicenseId = table.Column<Guid>(type: "uuid", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    KeyPrefix = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    KeyHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MaxInstances = table.Column<int>(type: "integer", nullable: false),
                    LeaseTtlSeconds = table.Column<int>(type: "integer", nullable: true),
                    AllowedOrigins = table.Column<string>(type: "text", nullable: true),
                    MetadataJson = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevocationReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    LastVerifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppLicenses", x => x.LicenseId);
                    table.ForeignKey(
                        name: "FK_AppLicenses_Application_AppId",
                        column: x => x.AppId,
                        principalSchema: "AUTH",
                        principalTable: "Application",
                        principalColumn: "AppId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppLicenseActivations",
                schema: "AUTH",
                columns: table => new
                {
                    ActivationId = table.Column<Guid>(type: "uuid", nullable: false),
                    LicenseId = table.Column<Guid>(type: "uuid", nullable: false),
                    InstanceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Origin = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    AppVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    FirstActivatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LeaseExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ClientIp = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppLicenseActivations", x => x.ActivationId);
                    table.ForeignKey(
                        name: "FK_AppLicenseActivations_AppLicenses_LicenseId",
                        column: x => x.LicenseId,
                        principalSchema: "AUTH",
                        principalTable: "AppLicenses",
                        principalColumn: "LicenseId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenseActivations_LicenseId",
                schema: "AUTH",
                table: "AppLicenseActivations",
                column: "LicenseId");

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenseActivations_LicenseId_InstanceId",
                schema: "AUTH",
                table: "AppLicenseActivations",
                columns: new[] { "LicenseId", "InstanceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenseActivations_Status",
                schema: "AUTH",
                table: "AppLicenseActivations",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenses_AppId",
                schema: "AUTH",
                table: "AppLicenses",
                column: "AppId");

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenses_KeyHash",
                schema: "AUTH",
                table: "AppLicenses",
                column: "KeyHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenses_KeyPrefix",
                schema: "AUTH",
                table: "AppLicenses",
                column: "KeyPrefix");

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenses_Status",
                schema: "AUTH",
                table: "AppLicenses",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppLicenseActivations",
                schema: "AUTH");

            migrationBuilder.DropTable(
                name: "AppLicenses",
                schema: "AUTH");
        }
    }
}
