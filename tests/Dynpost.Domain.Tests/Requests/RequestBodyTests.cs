using Dynpost.Domain.Requests;

namespace Dynpost.Domain.Tests.Requests;

public class RequestBodyTests
{
    [Fact]
    public void ToString_ListsTheFieldsOnlyWhenTheBodyHasThem()
    {
        Assert.Equal(
            "RequestBody { Type = Json, Content = {}, Variables = v }",
            new RequestBody(BodyType.Json, "{}", "v").ToString());

        var field = new FormField("name", "Ada");
        Assert.Equal(
            $"RequestBody {{ Type = Form, Content = , Variables = , Fields = [{field}] }}",
            RequestBody.WithFields(BodyType.Form, [field]).ToString());
    }
}
