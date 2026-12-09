using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProfOMat.Infrastructure.Datenbank.Migrationen;

/// <inheritdoc />
public partial class _20261209154103_GefachEckausschnitt : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Eckausschnitt an den unteren Wandecken (FA-517); bisherige Gefache haben keinen (0 × 0).
        migrationBuilder.AddColumn<decimal>(
            name: "AusschnittBreiteMm",
            table: "Gefache",
            type: "numeric",
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<decimal>(
            name: "AusschnittHoeheMm",
            table: "Gefache",
            type: "numeric",
            nullable: false,
            defaultValue: 0m);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AusschnittBreiteMm",
            table: "Gefache");

        migrationBuilder.DropColumn(
            name: "AusschnittHoeheMm",
            table: "Gefache");
    }
}
