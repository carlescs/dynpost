using Dynpost.Desktop.Hosting;

namespace Dynpost.Desktop.Tests.Hosting;

public sealed class BundledAssetsTests : IDisposable
{
    private readonly string _root;
    private readonly BundledAssets _assets;

    public BundledAssetsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"dynpost-assets-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
        _assets = new BundledAssets(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Handle_RootUrl_ServesIndexHtmlWithHtmlContentType()
    {
        File.WriteAllText(Path.Combine(_root, "index.html"), "<h1>Dynpost</h1>");

        using var stream = _assets.Handle(this, BundledAssets.Scheme, $"{BundledAssets.Scheme}://localhost/", out var contentType);

        Assert.NotNull(stream);
        Assert.Equal("text/html", contentType);
        using var reader = new StreamReader(stream);
        Assert.Equal("<h1>Dynpost</h1>", reader.ReadToEnd());
    }

    [Theory]
    [InlineData("app.js", "text/javascript")]
    [InlineData("chunk.mjs", "text/javascript")]
    [InlineData("styles.css", "text/css")]
    [InlineData("data.json", "application/json")]
    [InlineData("icon.svg", "image/svg+xml")]
    [InlineData("font.woff2", "font/woff2")]
    [InlineData("blob.unknown", "application/octet-stream")]
    public void Handle_KnownAndUnknownExtensions_SetsExpectedContentType(string fileName, string expectedContentType)
    {
        File.WriteAllText(Path.Combine(_root, fileName), "content");

        using var stream = _assets.Handle(this, BundledAssets.Scheme, $"{BundledAssets.Scheme}://localhost/{fileName}", out var contentType);

        Assert.NotNull(stream);
        Assert.Equal(expectedContentType, contentType);
    }

    [Fact]
    public void Handle_UrlEncodedSubfolderPath_ServesFile()
    {
        var sub = Path.Combine(_root, "my folder");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "hello world.txt"), "hi");

        using var stream = _assets.Handle(this, BundledAssets.Scheme, $"{BundledAssets.Scheme}://localhost/my%20folder/hello%20world.txt", out var contentType);

        Assert.NotNull(stream);
        Assert.Equal("text/plain", contentType);
    }

    [Theory]
    [InlineData("not-a-uri")]
    [InlineData("https://example.com/index.html")]
    [InlineData("app://localhost/missing.html")]
    [InlineData("app://localhost/../outside.txt")]
    [InlineData("app://localhost/%2e%2e/outside.txt")]
    public void Handle_InvalidWrongHostMissingOrEscapingUrl_ReturnsNull(string url)
    {
        var outside = Path.Combine(Path.GetDirectoryName(_root)!, "outside.txt");
        File.WriteAllText(outside, "secret");
        try
        {
            var stream = _assets.Handle(this, BundledAssets.Scheme, url, out var contentType);

            Assert.Null(stream);
            Assert.Equal("text/plain", contentType);
        }
        finally
        {
            if (File.Exists(outside))
            {
                File.Delete(outside);
            }
        }
    }

    [Fact]
    public void StartUri_PointsToLocalhostIndexHtml()
    {
        Assert.Equal("localhost", BundledAssets.StartUri.Host);
        Assert.Equal("/index.html", BundledAssets.StartUri.AbsolutePath);
    }
}
