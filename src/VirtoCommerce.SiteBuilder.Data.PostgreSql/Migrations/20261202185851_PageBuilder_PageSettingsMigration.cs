using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VirtoCommerce.SiteBuilder.Data.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class PageBuilder_PageSettingsMigration : Migration
    {
        private static readonly string[] _runIndexColumns = ["StoreId", "CreatedDate"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PageBuilderSettingsMigrationRun",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    StoreId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    HeartbeatDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ProcessedCount = table.Column<int>(type: "integer", nullable: false),
                    TotalCount = table.Column<int>(type: "integer", nullable: false),
                    Error = table.Column<string>(type: "text", nullable: true),
                    Summary = table.Column<string>(type: "text", nullable: true),
                    Report = table.Column<string>(type: "text", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ModifiedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ModifiedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PageBuilderSettingsMigrationRun", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PageBuilderSettingsMigrationBackup",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RunId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DocumentId = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    Version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    OriginalContent = table.Column<string>(type: "text", nullable: false),
                    WrittenVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PageBuilderSettingsMigrationBackup", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PageBuilderSettingsMigrationBackup_PageBuilderSettingsMigra~",
                        column: x => x.RunId,
                        principalTable: "PageBuilderSettingsMigrationRun",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PageBuilderSettingsMigrationBackup_RunId",
                table: "PageBuilderSettingsMigrationBackup",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_PageBuilderSettingsMigrationRun_StoreId_CreatedDate",
                table: "PageBuilderSettingsMigrationRun",
                columns: _runIndexColumns);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PageBuilderSettingsMigrationBackup");

            migrationBuilder.DropTable(
                name: "PageBuilderSettingsMigrationRun");
        }
    }
}
