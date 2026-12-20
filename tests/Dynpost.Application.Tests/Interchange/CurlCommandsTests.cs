using Dynpost.Application.Interchange;
using Dynpost.Domain.Http;
using Dynpost.Domain.Requests;

namespace Dynpost.Application.Tests.Interchange;

public sealed class CurlCommandsTests
{
    [Fact]
    public void AsWritten_HandlesAllAuthAndBodyVariants()
    {
        var basic = CurlCommands.AsWritten(new HttpRequestDefinition("Basic", RequestMethod.Get, "https://api.test/a", auth: new BasicAuth("ada", "pw")));
        Assert.Equal(("ada", "pw"), basic.User);
        Assert.False(basic.Digest);

        var digest = CurlCommands.AsWritten(new HttpRequestDefinition("Digest", RequestMethod.Get, "https://api.test/a", auth: new DigestAuth("ada", "pw")));
        Assert.True(digest.Digest);

        var apiQuery = CurlCommands.AsWritten(new HttpRequestDefinition("ApiQ", RequestMethod.Get, "https://api.test/a?x=1", auth: new ApiKeyAuth("k", "v", ApiKeyLocation.Query)));
        Assert.Contains("k=v", apiQuery.Url);

        var apiHeader = CurlCommands.AsWritten(new HttpRequestDefinition("ApiH", RequestMethod.Get, "https://api.test/a", auth: new ApiKeyAuth("X-Key", "v", ApiKeyLocation.Header)));
        Assert.Contains(KeyValuePair.Create("X-Key", "v"), apiHeader.Headers);

        var oauth = CurlCommands.AsWritten(new HttpRequestDefinition("OAuth", RequestMethod.Get, "https://api.test/a", auth: new OAuth2Auth(OAuth2Grant.ClientCredentials, "https://tok.test", "id")));
        Assert.Contains(KeyValuePair.Create("Authorization", $"Bearer {CopyAsCurl.AccessTokenPlaceholder}"), oauth.Headers);

        var text = CurlCommands.AsWritten(new HttpRequestDefinition("Text", RequestMethod.Post, "https://api.test/t", body: new RequestBody(BodyType.Text, "hi")));
        Assert.IsType<CurlTextBody>(text.Body);
        Assert.Contains(KeyValuePair.Create("Content-Type", "text/plain"), text.Headers);

        var gql = CurlCommands.AsWritten(new HttpRequestDefinition("Gql", RequestMethod.Get, "https://api.test/g", body: new RequestBody(BodyType.Graphql, "{ me }")));
        Assert.Equal("POST", gql.Method);
        Assert.IsType<CurlTextBody>(gql.Body);

        var bin = CurlCommands.AsWritten(new HttpRequestDefinition("Bin", RequestMethod.Post, "https://api.test/b", body: new RequestBody(BodyType.Binary, " /tmp/a.bin ")));
        Assert.Equal(new CurlFileBody("/tmp/a.bin"), bin.Body);

        var urlEnc = CurlCommands.AsWritten(new HttpRequestDefinition("Url", RequestMethod.Post, "https://api.test/u", body: new RequestBody(BodyType.UrlEncoded, "") { Fields = [new FormField("a", "1")] }));
        Assert.IsType<CurlUrlEncodedBody>(urlEnc.Body);

        var form = CurlCommands.AsWritten(new HttpRequestDefinition("Form", RequestMethod.Post, "https://api.test/f", body: new RequestBody(BodyType.Form, "") { Fields = [new FormField("a", "1")] }));
        Assert.IsType<CurlFormBody>(form.Body);
    }

    [Fact]
    public void Resolved_HandlesTextBinaryMultipartAndDigest()
    {
        var textReq = new OutgoingRequest(
            "POST",
            new Uri("https://api.test/t"),
            [],
            new TextBody("{\"a\":1}", "application/json"))
        {
            Digest = new DigestCredentials("ada", "pw"),
        };
        var textCmd = CurlCommands.Resolved(textReq);
        Assert.Equal(new CurlTextBody("{\"a\":1}"), textCmd.Body);
        Assert.True(textCmd.Digest);

        var binReq = new OutgoingRequest("PUT", new Uri("https://api.test/b"), [], new BinaryBody("/tmp/a.bin", "application/octet-stream"));
        Assert.Equal(new CurlFileBody("/tmp/a.bin"), CurlCommands.Resolved(binReq).Body);

        var multiReq = new OutgoingRequest(
            "POST",
            new Uri("https://api.test/m"),
            [],
            new MultipartBody([
                new MultipartField("title", "Q1", null, null, null),
                new MultipartField("file", null, "/tmp/q1.pdf", "application/pdf", "q1.pdf"),
            ]));
        var multiCmd = Assert.IsType<CurlFormBody>(CurlCommands.Resolved(multiReq).Body);
        Assert.Equal(2, multiCmd.Fields.Count);
    }
}
