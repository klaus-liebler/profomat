using System.Text.RegularExpressions;
using ProfOMat.Application.Betrieb;
using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Domain.Konten;

namespace ProfOMat.Application.Konten;

/// <summary>Eigener API-Schlüssel für Claude (FA-720): je Person, verschlüsselt gespeichert, nie wieder angezeigt.</summary>
public sealed partial class KontoDienst
{
    /// <summary>Prüft den Schlüssel bei der API (ohne Tokenverbrauch) und speichert ihn verschlüsselt. Angezeigt wird danach nur das Erkennungszeichen.</summary>
    public async Task KiSchluesselSetzenAsync(string? schluessel, CancellationToken abbruch = default)
    {
        var wer = await aktuell.ErmittelnAsync(abbruch);
        Rechte.Angemeldet(wer).Sicherstellen();
        var s = (schluessel ?? "").Trim();
        if (!KiSchluesselForm().IsMatch(s))
        {
            throw new FachlicherFehler("Das ist kein API-Schlüssel von Anthropic (beginnt mit „sk-ant-“, ohne Leerzeichen). Erzeugen unter console.anthropic.com → API Keys.");
        }

        var konto = await daten.FindenAsync<Konto>(wer.KontoIdPflicht, abbruch) ?? throw new FachlicherFehler("Konto nicht gefunden.");
        await kiLeser.SchluesselPruefenAsync(s, abbruch);
        konto.KiSchluesselSetzen(kiSchutz.Schuetzen(s), KiSchluesselHinweis(s));
        protokoll.Eintragen(wer, "Konto.KiSchluessel", "API-Schlüssel für Claude hinterlegt", konto.Id);
        await daten.SpeichernAsync(abbruch);
        await sicherheit.EintragenAsync("Konto.KiSchluessel", konto.Id, "API-Schlüssel für Claude hinterlegt", abbruch);
    }

    public async Task KiSchluesselEntfernenAsync(CancellationToken abbruch = default)
    {
        var wer = await aktuell.ErmittelnAsync(abbruch);
        Rechte.Angemeldet(wer).Sicherstellen();
        var konto = await daten.FindenAsync<Konto>(wer.KontoIdPflicht, abbruch) ?? throw new FachlicherFehler("Konto nicht gefunden.");
        if (konto.KiSchluessel is null)
        {
            return;
        }

        konto.KiSchluesselSetzen(null, null);
        protokoll.Eintragen(wer, "Konto.KiSchluessel", "API-Schlüssel für Claude entfernt", konto.Id);
        await daten.SpeichernAsync(abbruch);
        await sicherheit.EintragenAsync("Konto.KiSchluessel", konto.Id, "API-Schlüssel für Claude entfernt", abbruch);
    }

    /// <summary>Erkennungszeichen ohne den geheimen Teil: Anfang und die letzten vier Zeichen („sk-ant-…AbCd“).</summary>
    public static string KiSchluesselHinweis(string schluessel)
    {
        ArgumentNullException.ThrowIfNull(schluessel);
        return schluessel.Length < 24 ? "sk-ant-…" : $"{schluessel[..7]}…{schluessel[^4..]}";
    }

    [GeneratedRegex("^sk-ant-[A-Za-z0-9_-]{16,400}$")]
    private static partial Regex KiSchluesselForm();
}
