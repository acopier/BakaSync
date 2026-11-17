using BakaSync.Core.Validation;

namespace BakaSync.Core.Tests;

public sealed class SchoolUrlTests
{
    [Theory]
    [InlineData("school.example/bakalari", "https://school.example/bakalari/")]
    [InlineData("https://school.example/bakalari/", "https://school.example/bakalari/")]
    [InlineData("https://school.example/bakalari/login", "https://school.example/bakalari/")]
    [InlineData("https://school.example", "https://school.example/")]
    public void NormalizesValidBaseUrls(string input, string expected)
    {
        var ok = SchoolUrl.TryNormalize(input, out var uri, out var error);

        Assert.True(ok, error);
        Assert.NotNull(uri);
        Assert.Equal(expected, uri!.AbsoluteUri);
    }

    [Fact]
    public void RejectsInsecureRemoteUrl()
    {
        var ok = SchoolUrl.TryNormalize("http://school.example/bakalari", out _, out var error);

        Assert.False(ok);
        Assert.Contains("HTTPS", error);
    }

    [Fact]
    public void AllowsHttpForLocalhostDevelopment()
    {
        var ok = SchoolUrl.TryNormalize("http://localhost:5000", out var uri, out var error);

        Assert.True(ok, error);
        Assert.Equal("http://localhost:5000/", uri!.AbsoluteUri);
    }

    [Fact]
    public void RejectsEmbeddedCredentials()
    {
        var ok = SchoolUrl.TryNormalize("https://user:secret@school.example/bakalari", out _, out var error);

        Assert.False(ok);
        Assert.Contains("password", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RejectsQueryStrings()
    {
        var ok = SchoolUrl.TryNormalize("https://school.example/bakalari?x=1", out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void RejectsEmptyInput()
    {
        var ok = SchoolUrl.TryNormalize(" ", out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void AccountIdIsStableAndSchoolScoped()
    {
        var schoolA = new Uri("https://a.example/");
        var schoolB = new Uri("https://b.example/");

        var first = SchoolUrl.CreateAccountId(schoolA, "user");
        var second = SchoolUrl.CreateAccountId(schoolA, "user");
        var otherSchool = SchoolUrl.CreateAccountId(schoolB, "user");
        var otherUser = SchoolUrl.CreateAccountId(schoolA, "other-user");

        Assert.Equal(first, second);
        Assert.NotEqual(first, otherSchool);
        Assert.NotEqual(first, otherUser);
        Assert.Equal(24, first.Length);
    }
}
