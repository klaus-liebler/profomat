using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProfOMat.Infrastructure.Datenbank.Migrationen;

/// <inheritdoc />
public partial class _20261202153000_LedstrebeKommazahlen : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Erste LED als Kommazahl (Raster der Fächer passt nicht zum Raster der LEDs). integer → double precision ist verlustfrei;
        // „LedsJeZeile“ bleibt Text, bisherige ganze Zahlen gelten unverändert.
        migrationBuilder.AlterColumn<double>(
            name: "ErsteLed",
            table: "Ledstreben",
            type: "double precision",
            nullable: false,
            oldClrType: typeof(int),
            oldType: "integer");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<int>(
            name: "ErsteLed",
            table: "Ledstreben",
            type: "integer",
            nullable: false,
            oldClrType: typeof(double),
            oldType: "double precision");
    }
}
