using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddOutboxDispatch : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_OutboxMessages_ProcessedAtUtc_NextAttemptAtUtc_LeaseExpiresAtUtc",
            table: "OutboxMessages");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "DeadLetteredAtUtc",
            table: "OutboxMessages",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "OutboxConsumerReceipts",
            columns: table => new
            {
                MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ConsumerName = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutboxConsumerReceipts", x => new { x.MessageId, x.ConsumerName });
            });

        migrationBuilder.CreateTable(
            name: "PasswordChangedDemoEffects",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PasswordChangedDemoEffects", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessages_ProcessedAtUtc_DeadLetteredAtUtc_NextAttemptAtUtc_LeaseExpiresAtUtc",
            table: "OutboxMessages",
            columns: new[] { "ProcessedAtUtc", "DeadLetteredAtUtc", "NextAttemptAtUtc", "LeaseExpiresAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_PasswordChangedDemoEffects_MessageId",
            table: "PasswordChangedDemoEffects",
            column: "MessageId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OutboxConsumerReceipts");

        migrationBuilder.DropTable(
            name: "PasswordChangedDemoEffects");

        migrationBuilder.DropIndex(
            name: "IX_OutboxMessages_ProcessedAtUtc_DeadLetteredAtUtc_NextAttemptAtUtc_LeaseExpiresAtUtc",
            table: "OutboxMessages");

        migrationBuilder.DropColumn(
            name: "DeadLetteredAtUtc",
            table: "OutboxMessages");

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessages_ProcessedAtUtc_NextAttemptAtUtc_LeaseExpiresAtUtc",
            table: "OutboxMessages",
            columns: new[] { "ProcessedAtUtc", "NextAttemptAtUtc", "LeaseExpiresAtUtc" });
    }
}
