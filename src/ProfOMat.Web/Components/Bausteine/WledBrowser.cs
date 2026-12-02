using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

using ProfOMat.Application.Lagerverwaltung;

namespace ProfOMat.Web.Components.Bausteine;

/// <summary>
/// Pick-by-Light, Weg „Browser“ (FA-809): Der Dienst hat Rechte geprüft und die Farben berechnet; hier schickt <c>wled.js</c> sie vom
/// Browser aus an die Controller im lokalen Netz. Beim Weg „Server“ kommen die Rückmeldungen unverändert zurück.
/// </summary>
internal static class WledBrowser
{
    public static async Task<IReadOnlyList<Ledrueckmeldung>> AusfuehrenAsync(IJSRuntime js, NavigationManager navigation, Ledsendung sendung)
    {
        ArgumentNullException.ThrowIfNull(js);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(sendung);
        if (sendung.ImBrowser.Count == 0)
        {
            return sendung.Rueckmeldungen;
        }

        await using var modul = await js.InvokeAsync<IJSObjectReference>("import", navigation.ToAbsoluteUri("wled.js").ToString());
        var antworten = await modul.InvokeAsync<Antwort[]>("senden", sendung.ImBrowser);
        return antworten.Select(a => new Ledrueckmeldung(a.Adresse, a.Erfolgreich, a.Fehler)).ToList();
    }

    private sealed record Antwort(string Adresse, bool Erfolgreich, string? Fehler);
}
