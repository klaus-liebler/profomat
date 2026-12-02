using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProfOMat.Infrastructure.Datenbank.Migrationen;

/// <inheritdoc />
public partial class _20261202082931_Lagerverwaltung : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Lager",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                KontoId = table.Column<Guid>(type: "uuid", nullable: false),
                TeamId = table.Column<Guid>(type: "uuid", nullable: true),
                Bezeichnung = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Ort = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Art = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                Zeilen = table.Column<int>(type: "integer", nullable: false),
                Spalten = table.Column<int>(type: "integer", nullable: false),
                Angelegt = table.Column<long>(type: "bigint", nullable: false),
                LedAktiv = table.Column<bool>(type: "boolean", nullable: false),
                LedAdresse = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: true),
                LedHelligkeit = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Lager", x => x.Id);
                table.ForeignKey(
                    name: "FK_Lager_Konten_KontoId",
                    column: x => x.KontoId,
                    principalTable: "Konten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Lager_Laborteams_TeamId",
                    column: x => x.TeamId,
                    principalTable: "Laborteams",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "Lagerfaecher",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LagerId = table.Column<Guid>(type: "uuid", nullable: false),
                ElternId = table.Column<Guid>(type: "uuid", nullable: true),
                Zeile = table.Column<int>(type: "integer", nullable: false),
                Spalte = table.Column<int>(type: "integer", nullable: false),
                Kennung = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                UnterZeilen = table.Column<int>(type: "integer", nullable: false),
                UnterSpalten = table.Column<int>(type: "integer", nullable: false),
                Bezeichnung = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Notiz = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Lagerfaecher", x => x.Id);
                table.ForeignKey(
                    name: "FK_Lagerfaecher_Lager_LagerId",
                    column: x => x.LagerId,
                    principalTable: "Lager",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Ledstreben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LagerId = table.Column<Guid>(type: "uuid", nullable: false),
                Nr = table.Column<int>(type: "integer", nullable: false),
                Adresse = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: true),
                ErsteLed = table.Column<int>(type: "integer", nullable: false),
                LedsJeZeile = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Richtung = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Ledstreben", x => x.Id);
                table.ForeignKey(
                    name: "FK_Ledstreben_Lager_LagerId",
                    column: x => x.LagerId,
                    principalTable: "Lager",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Lagerinhalte",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FachId = table.Column<Guid>(type: "uuid", nullable: false),
                Art = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                Bezeichnung = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Seriennummer = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Menge = table.Column<int>(type: "integer", nullable: true),
                Notiz = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Lagerinhalte", x => x.Id);
                table.ForeignKey(
                    name: "FK_Lagerinhalte_Lagerfaecher_FachId",
                    column: x => x.FachId,
                    principalTable: "Lagerfaecher",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Lager_KontoId",
            table: "Lager",
            column: "KontoId");

        migrationBuilder.CreateIndex(
            name: "IX_Lager_TeamId",
            table: "Lager",
            column: "TeamId");

        migrationBuilder.CreateIndex(
            name: "IX_Lagerfaecher_LagerId_ElternId",
            table: "Lagerfaecher",
            columns: new[] { "LagerId", "ElternId" });

        migrationBuilder.CreateIndex(
            name: "IX_Lagerinhalte_FachId",
            table: "Lagerinhalte",
            column: "FachId");

        migrationBuilder.CreateIndex(
            name: "IX_Ledstreben_LagerId_Nr",
            table: "Ledstreben",
            columns: new[] { "LagerId", "Nr" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Lagerinhalte");

        migrationBuilder.DropTable(
            name: "Ledstreben");

        migrationBuilder.DropTable(
            name: "Lagerfaecher");

        migrationBuilder.DropTable(
            name: "Lager");
    }
}
