using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProfOMat.Infrastructure.Datenbank.Migrationen;

/// <inheritdoc />
public partial class _20261204120000_LagerEtikettenformat : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Etikettenformat je Lager (FA-813); vorhandene Lager bekommen das Standardformat „DIN A6 auf DIN A4“.
        migrationBuilder.AddColumn<string>(
            name: "Etikettenformat",
            table: "Lager",
            type: "character varying(40)",
            maxLength: 40,
            nullable: false,
            defaultValue: "a6-a4");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Etikettenformat",
            table: "Lager");
    }
}
