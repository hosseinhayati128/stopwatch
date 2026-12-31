using Xunit;
namespace StopwatchOverlay.Tests;

public class PocketDriveTests
{
    [Fact]
    public void PkceUsesRfc7636Challenge()
    {
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            PocketDrive.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
    }

    [Theory]
    [InlineData("?state=s&code=ok","ok")]
    [InlineData("?state=x&code=ok",null)]
    [InlineData("?error=access_denied&state=s&code=ok",null)]
    [InlineData("other?state=s&code=ok",null)]
    public void CallbackRequiresMatchingState(string query, string? expected)
        => Assert.Equal(expected, PocketDrive.Callback(new System.Uri("http://127.0.0.1/" + query), "s"));

    [Fact]
    public void NamesMatchAndroidRules()
    {
        PocketDrive.Profile[] existing = [new(System.Guid.NewGuid(), "Café")];
        Assert.Throws<System.ArgumentException>(() => PocketDrive.Validate(" CAFE\u0301 ",existing));
        Assert.Throws<System.ArgumentException>(() => PocketDrive.Validate(" ",existing));
        Assert.Throws<System.ArgumentException>(() => PocketDrive.Validate(new string('x',41),existing));
        Assert.Equal("شخصی", PocketDrive.Validate(" شخصی ",existing));
    }
}
