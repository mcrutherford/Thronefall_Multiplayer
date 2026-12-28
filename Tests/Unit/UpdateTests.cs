using System.IO;
using System.Reflection;
using ThronefallMP.Network;
using Xunit;

namespace ThronefallMP.Tests;

public class UpdateTests
{
    // Shortened from what GitHub sends. The game used to miss the list of files and offered no update for weeks.
    private const string Release = """
        {
          "tag_name": "v1.3.9.12",
          "name": "1.3.9.12",
          "assets": [
            { "name": "source.zip", "browser_download_url": "https://example.com/source.zip", "digest": "sha256:00" },
            {
              "name": "com.badwolf.thronefall_mp.dll",
              "browser_download_url": "https://example.com/mod.dll",
              "digest": "sha256:63e893e2"
            }
          ]
        }
        """;

    [Fact]
    public void FindsTheDllOfARelease()
    {
        var asset = GitHubUpdater.Parse(Release);

        Assert.Equal("1.3.9.12", asset.Version);
        Assert.Equal("https://example.com/mod.dll", asset.Url);
        Assert.Equal("sha256:63e893e2", asset.Digest);
    }

    [Theory]
    [InlineData("""{ "tag_name": "v2.0", "assets": [] }""")]
    [InlineData("""{ "tag_name": "v2.0" }""")]
    public void AReleaseWithoutTheDllHasNoUrl(string json)
    {
        var asset = GitHubUpdater.Parse(json);

        Assert.Equal("2.0", asset.Version);
        Assert.Null(asset.Url);
    }

    // Players see what a version changes in the README; a release without its section was forgotten there.
    [Fact]
    public void TheReadmeDescribesThisVersion()
    {
        var version = typeof(Plugin).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];

        Assert.Contains($"## {version}:", File.ReadAllText("README.md"));
    }
}

public class InviteTests
{
    [Fact]
    public void ReadsItsOwnLink()
    {
        var lobby = new Steamworks.CSteamID(109775244780141828);

        Assert.True(Network.Network.TryParseInvite("109775244780141828", out var fromId));
        Assert.Equal(lobby, fromId);
        Assert.True(Network.Network.TryParseInvite(
            " steam://joinlobby/2239150/109775244780141828/76561198000000000\n", out var fromLink));
        Assert.Equal(lobby, fromLink);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("steam://joinlobby/2239150")]
    [InlineData("https://example.com/109775244780141828")]
    public void IgnoresOtherText(string clipboard) =>
        Assert.False(Network.Network.TryParseInvite(clipboard, out _));
}
