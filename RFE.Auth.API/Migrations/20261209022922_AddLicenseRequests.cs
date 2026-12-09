using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RFE.Auth.API.Migrations
{
    /// <inheritdoc />
    public partial class AddLicenseRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppLicenseRequests",
                schema: "AUTH",
                columns: table => new
                {
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    AppId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequesterName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    RequesterEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Organization = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    InstanceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Origin = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    RequestedMaxInstances = table.Column<int>(type: "integer", nullable: false),
                    UseCaseNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    TrackingCodeHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewNotes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IssuedLicenseId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppLicenseRequests", x => x.RequestId);
                    table.ForeignKey(
                        name: "FK_AppLicenseRequests_AppLicenses_IssuedLicenseId",
                        column: x => x.IssuedLicenseId,
                        principalSchema: "AUTH",
                        principalTable: "AppLicenses",
                        principalColumn: "LicenseId",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_AppLicenseRequests_Application_AppId",
                        column: x => x.AppId,
                        principalSchema: "AUTH",
                        principalTable: "Application",
                        principalColumn: "AppId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenseRequests_AppId",
                schema: "AUTH",
                table: "AppLicenseRequests",
                column: "AppId");

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenseRequests_CreatedAt",
                schema: "AUTH",
                table: "AppLicenseRequests",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenseRequests_IssuedLicenseId",
                schema: "AUTH",
                table: "AppLicenseRequests",
                column: "IssuedLicenseId");

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenseRequests_RequesterEmail",
                schema: "AUTH",
                table: "AppLicenseRequests",
                column: "RequesterEmail");

            migrationBuilder.CreateIndex(
                name: "IX_AppLicenseRequests_Status",
                schema: "AUTH",
                table: "AppLicenseRequests",
                column: "Status");

            migrationBuilder.Sql(@"
                CREATE UNIQUE INDEX ""IX_AppLicenseRequests_PendingDedup""
                ON ""AUTH"".""AppLicenseRequests"" (""AppId"", LOWER(""RequesterEmail""), COALESCE(""InstanceId"", ''))
                WHERE ""Status"" = 'Pending';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"DROP INDEX IF EXISTS ""AUTH"".""IX_AppLicenseRequests_PendingDedup"";");

            migrationBuilder.DropTable(
                name: "AppLicenseRequests",
                schema: "AUTH");
        }
    }
}
