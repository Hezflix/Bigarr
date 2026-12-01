using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bigarr.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DiscordEpisodeImportGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GroupKey",
                table: "WebhookDeliveries",
                type: "TEXT",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GroupedEventIds",
                table: "WebhookDeliveries",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WebhookDeliveries_EndpointId_GroupKey",
                table: "WebhookDeliveries",
                columns: new[] { "EndpointId", "GroupKey" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WebhookDeliveries_EndpointId_GroupKey",
                table: "WebhookDeliveries");

            migrationBuilder.DropColumn(
                name: "GroupKey",
                table: "WebhookDeliveries");

            migrationBuilder.DropColumn(
                name: "GroupedEventIds",
                table: "WebhookDeliveries");
        }
    }
}
