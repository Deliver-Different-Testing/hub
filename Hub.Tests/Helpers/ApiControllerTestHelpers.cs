using Microsoft.AspNetCore.Mvc;

namespace Hub.Tests.Helpers;

public static class ApiControllerTestHelpers
{
    public static T Body<T>(IActionResult result, int status)
    {
        var obj = Assert.IsType<ObjectResult>(result, exactMatch: false);
        Assert.Equal(status, obj.StatusCode ?? 200);
        return Assert.IsType<T>(obj.Value, exactMatch: false);
    }
}
