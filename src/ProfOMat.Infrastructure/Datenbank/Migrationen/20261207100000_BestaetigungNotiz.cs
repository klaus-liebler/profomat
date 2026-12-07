using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProfOMat.Infrastructure.Datenbank.Migrationen;

/// <inheritdoc />
public partial class _20261207100000_BestaetigungNotiz : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Themenbestätigung von Hand mit Notiz (FA-614); bisherige Bestätigungen kamen alle über den persönlichen Link.
        migrationBuilder.AddColumn<string>(
            name: "BestaetigungNotiz",
            table: "Teammitglieder",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "BestaetigungNotiz",
            table: "Teammitglieder");
    }
}
