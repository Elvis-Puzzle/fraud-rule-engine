using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FraudEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutboxAndUniqueFraudCaseTransaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_fraud_cases_transaction_id",
                schema: "fraud_rule_engine",
                table: "fraud_cases");

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                schema: "fraud_rule_engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "text", nullable: false),
                    message_key = table.Column<string>(type: "text", nullable: false),
                    payload = table.Column<byte[]>(type: "bytea", nullable: false),
                    correlation_id = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_messages", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_fraud_cases_transaction_id",
                schema: "fraud_rule_engine",
                table: "fraud_cases",
                column: "transaction_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_pending",
                schema: "fraud_rule_engine",
                table: "outbox_messages",
                column: "created_at",
                filter: "processed_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "fraud_rule_engine");

            migrationBuilder.DropIndex(
                name: "ix_fraud_cases_transaction_id",
                schema: "fraud_rule_engine",
                table: "fraud_cases");

            migrationBuilder.CreateIndex(
                name: "ix_fraud_cases_transaction_id",
                schema: "fraud_rule_engine",
                table: "fraud_cases",
                column: "transaction_id");
        }
    }
}
