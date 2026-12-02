using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProfOMat.Infrastructure.Datenbank.Migrationen;

/// <inheritdoc />
public partial class _20261202083737_LagerLedWeg : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "LedWeg",
            table: "Lager",
            type: "character varying(40)",
            maxLength: 40,
            nullable: false,
            defaultValue: "Server");   // bestehende Lager: Weg „Server“ wie bisher (Enums werden als Text gespeichert)
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "LedWeg",
            table: "Lager");
    }
}
