using System.Net;

using Microsoft.AspNetCore.Components;

namespace ProfOMat.Web.Components.Bausteine;

/// <summary>
/// Übersetzter Satz mit hervorgehobenen Teilen (mehrsprachige Oberfläche, coreperfect WK-701 ff.): Platzhalter <c>{0}</c>, <c>{1}</c> … im
/// Satz werden zu <c>&lt;b&gt;</c> bzw. <c>&lt;i&gt;</c> um den jeweiligen Teil. Satz und Teile werden kodiert, Markup kommt nur von hier.
/// </summary>
public static class Hervorhebung
{
    /// <summary>Teile fett (<c>b</c>).</summary>
    public static MarkupString Fett(string satz, params string[] teile) => Mit("b", satz, teile);

    /// <summary>Teile kursiv (<c>i</c>), z. B. Menüwege.</summary>
    public static MarkupString Kursiv(string satz, params string[] teile) => Mit("i", satz, teile);

    private static MarkupString Mit(string tag, string satz, string[] teile)
    {
        ArgumentNullException.ThrowIfNull(satz);
        var html = WebUtility.HtmlEncode(satz);
        for (var i = 0; i < teile.Length; i++)
        {
            html = html.Replace("{" + i + "}", $"<{tag}>{WebUtility.HtmlEncode(teile[i])}</{tag}>", StringComparison.Ordinal);
        }

        return new MarkupString(html);
    }
}
