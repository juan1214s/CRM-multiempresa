using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WebhookDeliveryLease : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "locked_until",
                table: "webhook_deliveries",
                type: "timestamp with time zone",
                nullable: true);

            // xmin es una columna de sistema de Postgres: Npgsql no genera SQL para esta operación (ver el script
            // de la migración). Queda aquí porque el modelo la declara como token de concurrencia.
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "webhook_deliveries",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "locked_until",
                table: "webhook_deliveries");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "webhook_deliveries");
        }
    }
}
