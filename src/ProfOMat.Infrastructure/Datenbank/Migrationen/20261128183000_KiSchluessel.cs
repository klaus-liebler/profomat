using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProfOMat.Infrastructure.Datenbank.Migrationen;

/// <summary>Eigener API-Schlüssel für Claude je Konto (FA-720), verschlüsselt mit Data Protection, dazu das Erkennungszeichen für die Anzeige.</summary>
public partial class _20261128183000_KiSchluessel : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "KiSchluessel",
            table: "Konten",
            type: "character varying(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "KiSchluesselHinweis",
            table: "Konten",
            type: "character varying(40)",
            maxLength: 40,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "KiSchluessel",
            table: "Konten");

        migrationBuilder.DropColumn(
            name: "KiSchluesselHinweis",
            table: "Konten");
    }
}
