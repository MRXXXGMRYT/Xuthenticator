using Xuthenticator.Core.Updates;

namespace Xuthenticator.Core.Tests;

public class UpdateManifestTests
{
    [Theory]
    [InlineData("v1.4.0", 1, 4, 0)]
    [InlineData("1.4.0", 1, 4, 0)]
    [InlineData("V2.0", 2, 0, 0)]
    [InlineData("v1.4.0-beta.1", 1, 4, 0)]
    [InlineData("v1.4.0+meta", 1, 4, 0)]
    [InlineData("v1.2.3.4", 1, 2, 3)]
    public void ParseVersion_ValidTags(string tag, int major, int minor, int build)
    {
        var version = UpdateManifest.ParseVersion(tag);
        Assert.NotNull(version);
        Assert.Equal(major, version!.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(build, version.Build);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nightly")]
    [InlineData("v1")]
    [InlineData("v1.x.0")]
    [InlineData("v1.2.3.4.5")]
    public void ParseVersion_InvalidTags(string tag)
    {
        Assert.Null(UpdateManifest.ParseVersion(tag));
    }

    [Fact]
    public void IsNewer_ComparesMajorMinorBuild()
    {
        Assert.True(UpdateManifest.IsNewer(new Version(1, 4, 0), new Version(1, 3, 0, 0)));
        Assert.True(UpdateManifest.IsNewer(new Version(1, 3, 1), new Version(1, 3, 0)));
        Assert.True(UpdateManifest.IsNewer(new Version(2, 0, 0), new Version(1, 9, 9)));
        Assert.False(UpdateManifest.IsNewer(new Version(1, 3, 0), new Version(1, 3, 0, 0)));
        Assert.False(UpdateManifest.IsNewer(new Version(1, 2, 9), new Version(1, 3, 0)));
    }

    [Fact]
    public void FormatVersion_ReturnsThreeParts()
    {
        Assert.Equal("1.4.0", UpdateManifest.FormatVersion(new Version(1, 4, 0, 0)));
        Assert.Equal("2.0.0", UpdateManifest.FormatVersion(new Version(2, 0)));
    }

    [Fact]
    public void ParseLatestRelease_ReadsVersionAndAssets()
    {
        const string json = """
        {
          "tag_name": "v1.4.0",
          "html_url": "https://github.com/MRXXXGMRYT/Xuthenticator/releases/tag/v1.4.0",
          "draft": false,
          "prerelease": false,
          "assets": [
            { "name": "Xuthenticator-1.4.0.exe", "browser_download_url": "https://example.test/portable.exe", "size": 123 },
            { "name": "Xuthenticator-Setup-1.4.0.exe", "browser_download_url": "https://example.test/setup.exe", "size": 456 },
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://example.test/SHA256SUMS.txt", "size": 99 }
          ]
        }
        """;

        var release = UpdateManifest.ParseLatestRelease(json);
        Assert.NotNull(release);
        Assert.Equal(new Version(1, 4, 0), release!.Version);
        Assert.Equal("v1.4.0", release.TagName);
        Assert.Equal(3, release.Assets.Count);
        var installer = UpdateManifest.FindInstallerAsset(release);
        Assert.NotNull(installer);
        Assert.Equal("Xuthenticator-Setup-1.4.0.exe", installer!.Name);
        Assert.Equal("https://example.test/setup.exe", installer.DownloadUrl);
        Assert.Equal(456, installer.Size);
        Assert.NotNull(UpdateManifest.FindAsset(release, "SHA256SUMS.txt"));
    }

    [Fact]
    public void ParseLatestRelease_RejectsDraftPrereleaseAndGarbage()
    {
        Assert.Null(UpdateManifest.ParseLatestRelease("not json"));
        Assert.Null(UpdateManifest.ParseLatestRelease("""{ "tag_name": "v1.4.0", "draft": true }"""));
        Assert.Null(UpdateManifest.ParseLatestRelease("""{ "tag_name": "v1.4.0", "prerelease": true }"""));
        Assert.Null(UpdateManifest.ParseLatestRelease("""{ "tag_name": "nightly" }"""));
    }

    [Fact]
    public void FindInstallerAsset_FallsBackToAnySetupExe()
    {
        var release = new ReleaseInfo(new Version(1, 4, 0), "v1.4.0", string.Empty,
        [
            new UpdateAsset("Xuthenticator-1.4.0.exe", "https://example.test/portable.exe", 1),
            new UpdateAsset("Xuthenticator-Setup-1.4.0-rc.exe", "https://example.test/setup.exe", 2),
        ]);

        var installer = UpdateManifest.FindInstallerAsset(release);
        Assert.NotNull(installer);
        Assert.Equal("Xuthenticator-Setup-1.4.0-rc.exe", installer!.Name);
    }

    [Fact]
    public void ParseChecksums_ReadsGnuStyleLines()
    {
        const string text = """
        # comment
        15C4B3116E9BB62398DD9ACE06076877849E1951D8B085E8E1BA5CAB4A04A150  Xuthenticator-1.3.0.exe
        ddf5784eae5f8b4ea8de9c3f8712f6595a1652109ce18d05bb1ccd83f95abeb3 *Xuthenticator-Setup-1.3.0.exe
        not-a-hash  ignored.bin
        """;

        var sums = UpdateManifest.ParseChecksums(text);
        Assert.Equal(2, sums.Count);
        Assert.Equal("15c4b3116e9bb62398dd9ace06076877849e1951d8b085e8e1ba5cab4a04a150",
            UpdateManifest.ExpectedChecksum(sums, "Xuthenticator-1.3.0.exe"));
        Assert.Equal("ddf5784eae5f8b4ea8de9c3f8712f6595a1652109ce18d05bb1ccd83f95abeb3",
            UpdateManifest.ExpectedChecksum(sums, "XUTHENTICATOR-SETUP-1.3.0.EXE"));
        Assert.Null(UpdateManifest.ExpectedChecksum(sums, "ignored.bin"));
        Assert.Null(UpdateManifest.ExpectedChecksum(sums, "missing.exe"));
    }
}
