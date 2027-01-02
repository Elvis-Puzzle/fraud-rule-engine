using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FraudEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVersionedRuleSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "rule_settings_version",
                schema: "fraud_rule_engine",
                table: "fraud_cases",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "merchant_blacklist",
                schema: "fraud_rule_engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    value = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    added_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    removed_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_merchant_blacklist", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rule_settings_versions",
                schema: "fraud_rule_engine",
                columns: table => new
                {
                    version = table.Column<int>(type: "integer", nullable: false),
                    settings = table.Column<string>(type: "jsonb", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rule_settings_versions", x => x.version);
                });

            migrationBuilder.CreateIndex(
                name: "ix_merchant_blacklist_active",
                schema: "fraud_rule_engine",
                table: "merchant_blacklist",
                columns: new[] { "kind", "value" },
                unique: true,
                filter: "removed_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "merchant_blacklist",
                schema: "fraud_rule_engine");

            migrationBuilder.DropTable(
                name: "rule_settings_versions",
                schema: "fraud_rule_engine");

            migrationBuilder.DropColumn(
                name: "rule_settings_version",
                schema: "fraud_rule_engine",
                table: "fraud_cases");
        }
    }
}
