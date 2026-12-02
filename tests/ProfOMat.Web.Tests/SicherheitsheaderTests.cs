using ProfOMat.Web.Sicherheit;

namespace ProfOMat.Web.Tests;

/// <summary>CSP: zusätzliche Ziele für Pick-by-Light aus dem Browser (Lager:BrowserZiele, FA-809).</summary>
public sealed class SicherheitsheaderTests
{
    [Fact]
    public void Ohne_Ziele_bleibt_connect_src_eng()
        => Sicherheitsheader.Csp(null).ShouldContain("connect-src 'self' ws: wss:; ");

    [Fact]
    public void Gueltige_Ziele_kommen_in_connect_src()
        => Sicherheitsheader.Csp(null, ["http://192.168.10.40", " http://*.local ", "http://wled-regal:8080", "http://[fd00::40]", "http:"])
            .ShouldContain("connect-src 'self' ws: wss: http://192.168.10.40 http://*.local http://wled-regal:8080 http://[fd00::40] http:; ");

    [Theory]
    [InlineData("http://x; script-src *")]
    [InlineData("'unsafe-inline'")]
    [InlineData("http://wled/json")]
    [InlineData("ftp://wled")]
    [InlineData("*")]
    [InlineData("")]
    public void Ungueltige_Ziele_werden_ignoriert(string ziel)
        => Sicherheitsheader.Csp(null, [ziel]).ShouldContain("connect-src 'self' ws: wss:; ");
}
