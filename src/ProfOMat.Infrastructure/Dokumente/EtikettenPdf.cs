using PdfSharp.Drawing;
using PdfSharp.Pdf;
using ProfOMat.Application.Lagerverwaltung;
using ProfOMat.Domain.Lagerverwaltung;
using QRCoder;

namespace ProfOMat.Infrastructure.Dokumente;

/// <summary>
/// Etiketten für Fächer (FA-813) auf Bögen nach <see cref="Etikettenbogen"/>: Lager (klein), Kennung (groß), Beschriftung, Inhalte und ein
/// QR-Code mit dem Link auf die Fachseite. Hochformatige Etiketten tragen den QR-Code unten, alle anderen rechts. Der QR-Code wird als
/// Vektor gezeichnet (scharf in jeder Größe). Bei Bögen mit Schnittmarken liegen die Marken auf den Schnittlinien am Blattrand und an den
/// inneren Kreuzungen, wo sie nach dem Schneiden nicht stören.
/// </summary>
internal sealed class EtikettenPdf : IEtikettenPdf
{
    private const string Schrift = "Arial";

    static EtikettenPdf() => Schriften.Einrichten();

    public byte[] Erzeugen(string titel, Etikettenbogen bogen, int start, IReadOnlyList<Etikett> etiketten)
    {
        ArgumentNullException.ThrowIfNull(bogen);
        ArgumentNullException.ThrowIfNull(etiketten);
        using var dok = new PdfDocument();
        dok.Info.Title = titel;
        dok.Info.Author = "ProfOMat";
        XGraphics? g = null;
        var platz = Math.Clamp(start, 1, bogen.JeBlatt) - 1;
        try
        {
            foreach (var e in etiketten)
            {
                if (g is null || platz >= bogen.JeBlatt)
                {
                    if (g is not null)
                    {
                        platz = 0;
                    }

                    g?.Dispose();
                    var seite = dok.AddPage();
                    seite.Width = XUnit.FromMillimeter(bogen.SeitenBreite);
                    seite.Height = XUnit.FromMillimeter(bogen.SeitenHoehe);
                    g = XGraphics.FromPdfPage(seite);
                    if (bogen.Schnittmarken)
                    {
                        Schnittmarken(g, bogen);
                    }
                }

                var (x, y) = bogen.Ecke(platz++);
                Zeichnen(g, e, x, y, bogen.Breite, bogen.Hoehe);
            }
        }
        finally
        {
            g?.Dispose();
        }

        if (dok.PageCount == 0)
        {
            dok.AddPage();
        }

        using var strom = new MemoryStream();
        dok.Save(strom, false);
        return strom.ToArray();
    }

    /// <summary>Ein Etikett mit linker oberer Ecke (x, y) in mm.</summary>
    internal static void Zeichnen(XGraphics g, Etikett e, double x, double y, double b, double h)
    {
        var rand = Math.Clamp(Math.Min(b, h) * 0.08, 2.5, 7);
        var hoch = h >= b * 1.2;
        var qr = hoch ? Math.Min(Math.Min(b - (2 * rand), h * 0.4), 55) : Math.Min(Math.Min(h - (2 * rand), b * 0.4), 55);
        var state = g.Save();
        g.IntersectClip(new XRect(Mm(x), Mm(y), Mm(b), Mm(h)));
        double tb, th;
        if (hoch)
        {
            QrZeichnen(g, e.Link, x + ((b - qr) / 2), y + h - rand - qr, qr);
            (tb, th) = (b - (2 * rand), h - (3 * rand) - qr);
        }
        else
        {
            QrZeichnen(g, e.Link, x + b - rand - qr, y + ((h - qr) / 2), qr);
            (tb, th) = (b - (3 * rand) - qr + (qr * 0.08), h - (2 * rand));   // der QR-Code bringt seine eigene Ruhezone mit
        }

        Text(g, e, x + rand, y + rand, tb, th);
        g.Restore(state);
    }

    /// <summary>Texte im Bereich (x, y, b, h): Lager, Kennung, Beschriftung, Inhalte – Größen nach der Höhe, bei Bedarf kleiner.</summary>
    private static void Text(XGraphics g, Etikett e, double x, double y, double b, double h)
    {
        var s = Math.Clamp(h / 31, 0.8, 2.6);
        var klein = Math.Min(6.5 * s, 11);
        var kennungPt = Math.Min(h * 0.3 / 0.3528, 72);
        var unten = y + h;

        y = Zeile(g, e.Lager, x, y, b, klein, false, XColors.DimGray, unten, 1);
        y = Zeile(g, e.Kennung, x, y, b, Passend(g, e.Kennung, kennungPt, true, b), true, XColors.Black, unten, 1);
        if (e.Bezeichnung is { } bez)
        {
            y = Zeile(g, bez, x, y + (0.6 * s), b, Math.Min(10 * s, 22), true, XColors.Black, unten, 3);
        }

        if (e.Inhalte.Count > 0)
        {
            var pt = Math.Min(7 * s, 13);
            y += 0.6 * s;
            foreach (var t in e.Inhalte)
            {
                var weiter = Zeile(g, t, x, y, b, pt, false, XColors.Black, unten, 2);
                if (weiter == y)
                {
                    break;
                }

                y = weiter;
            }
        }
    }

    /// <summary>Schriftgröße, bei der <paramref name="text"/> in eine Zeile der Breite <paramref name="b"/> passt (höchstens <paramref name="pt"/>).</summary>
    private static double Passend(XGraphics g, string text, double pt, bool fett, double b)
    {
        var breite = g.MeasureString(text, Font(pt, fett)).Width;
        return breite <= Mm(b) ? pt : Math.Max(5, pt * Mm(b) / breite);
    }

    /// <summary>Text umbrechen (höchstens <paramref name="maxZeilen"/>, sonst „…“) und zeichnen, solange er über <paramref name="unten"/> passt; gibt das neue y zurück.</summary>
    private static double Zeile(XGraphics g, string text, double x, double y, double b, double pt, bool fett, XColor farbe, double unten, int maxZeilen)
    {
        var schrift = Font(pt, fett);
        var hoehe = pt * 0.3528 * 1.18;
        var pinsel = new XSolidBrush(farbe);
        var zeilen = Umbrechen(g, text, schrift, Mm(b));
        if (zeilen.Count > maxZeilen)
        {
            zeilen = [.. zeilen.Take(maxZeilen)];
            zeilen[^1] = Kuerzen(g, zeilen[^1] + " …", schrift, Mm(b));
        }

        foreach (var z in zeilen)
        {
            if (y + hoehe > unten + 0.01)
            {
                break;
            }

            g.DrawString(z, schrift, pinsel, new XRect(Mm(x), Mm(y), Mm(b), Mm(hoehe)), XStringFormats.TopLeft);
            y += hoehe;
        }

        return y;
    }

    private static List<string> Umbrechen(XGraphics g, string text, XFont schrift, double breite)
    {
        var zeilen = new List<string>();
        var aktuell = "";
        foreach (var wort in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var versuch = aktuell.Length == 0 ? wort : $"{aktuell} {wort}";
            if (g.MeasureString(versuch, schrift).Width <= breite)
            {
                aktuell = versuch;
                continue;
            }

            if (aktuell.Length > 0)
            {
                zeilen.Add(aktuell);
            }

            aktuell = wort;
            while (aktuell.Length > 1 && g.MeasureString(aktuell, schrift).Width > breite)
            {
                // Wort länger als die Zeile: hart trennen
                var n = aktuell.Length - 1;
                while (n > 1 && g.MeasureString(aktuell[..n], schrift).Width > breite)
                {
                    n--;
                }

                zeilen.Add(aktuell[..n]);
                aktuell = aktuell[n..];
            }
        }

        if (aktuell.Length > 0)
        {
            zeilen.Add(aktuell);
        }

        return zeilen;
    }

    /// <summary>Text mit „…“ am Ende, so weit gekürzt, dass er in die Breite passt.</summary>
    private static string Kuerzen(XGraphics g, string text, XFont schrift, double breite)
    {
        var t = text.EndsWith(" …", StringComparison.Ordinal) ? text[..^2] : text;
        while (t.Length > 1 && g.MeasureString(t.TrimEnd() + " …", schrift).Width > breite)
        {
            t = t[..^1];
        }

        return t.TrimEnd() + " …";
    }

    /// <summary>QR-Code (Fehlerkorrektur M) als Vektor, Kantenlänge <paramref name="groesse"/> mm einschließlich Ruhezone.</summary>
    internal static void QrZeichnen(XGraphics g, string inhalt, double x, double y, double groesse)
    {
        using var daten = QRCodeGenerator.GenerateQrCode(inhalt, QRCodeGenerator.ECCLevel.M);
        var matrix = daten.ModuleMatrix;
        var n = matrix.Count;
        var m = groesse / n;
        var pfad = new XGraphicsPath { FillMode = XFillMode.Winding };
        for (var zeile = 0; zeile < n; zeile++)
        {
            var reihe = matrix[zeile];
            for (var spalte = 0; spalte < n; spalte++)
            {
                if (!reihe[spalte])
                {
                    continue;
                }

                var ende = spalte;
                while (ende + 1 < n && reihe[ende + 1])
                {
                    ende++;
                }

                pfad.AddRectangle(Mm(x + (spalte * m)), Mm(y + (zeile * m)), Mm((ende - spalte + 1) * m), Mm(m * 1.02));
                spalte = ende;
            }
        }

        g.DrawPath(XBrushes.Black, pfad);
    }

    /// <summary>Schnittmarken auf allen Schnittlinien (nicht am Blattrand): am Blattrand 5–11 mm vom Rand, an inneren Kreuzungen ein Kreuz ±3 mm.</summary>
    private static void Schnittmarken(XGraphics g, Etikettenbogen bogen)
    {
        var stift = new XPen(XColors.Black, Mm(0.15));
        var xs = Linien(bogen.RandLinks, bogen.Breite, bogen.AbstandX, bogen.Spalten).Where(v => v > 1 && v < bogen.SeitenBreite - 1).ToList();
        var ys = Linien(bogen.RandOben, bogen.Hoehe, bogen.AbstandY, bogen.Zeilen).Where(v => v > 1 && v < bogen.SeitenHoehe - 1).ToList();
        const double Innen = 5, Aussen = 11, Kreuz = 3;
        foreach (var x in xs)
        {
            g.DrawLine(stift, Mm(x), Mm(Innen), Mm(x), Mm(Aussen));
            g.DrawLine(stift, Mm(x), Mm(bogen.SeitenHoehe - Aussen), Mm(x), Mm(bogen.SeitenHoehe - Innen));
        }

        foreach (var y in ys)
        {
            g.DrawLine(stift, Mm(Innen), Mm(y), Mm(Aussen), Mm(y));
            g.DrawLine(stift, Mm(bogen.SeitenBreite - Aussen), Mm(y), Mm(bogen.SeitenBreite - Innen), Mm(y));
        }

        foreach (var x in xs)
        {
            foreach (var y in ys)
            {
                g.DrawLine(stift, Mm(x - Kreuz), Mm(y), Mm(x + Kreuz), Mm(y));
                g.DrawLine(stift, Mm(x), Mm(y - Kreuz), Mm(x), Mm(y + Kreuz));
            }
        }
    }

    /// <summary>Schnittlinien einer Richtung: Kanten aller Etiketten (bei Abstand beide Kanten).</summary>
    private static IEnumerable<double> Linien(double rand, double groesse, double abstand, int anzahl)
    {
        var linien = new SortedSet<double>();
        for (var i = 0; i < anzahl; i++)
        {
            var a = rand + (i * (groesse + abstand));
            linien.Add(Math.Round(a, 3));
            linien.Add(Math.Round(a + groesse, 3));
        }

        return linien;
    }

    private static XFont Font(double pt, bool fett) => new(Schrift, pt, fett ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    private static double Mm(double mm) => XUnit.FromMillimeter(mm).Point;
}
