using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using TOOL_VIETSUB.Contracts;
using TOOL_VIETSUB.Controllers;
using TOOL_VIETSUB_APP.Api;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class CloudTranslationProxySecurityTests
{
    [Fact]
    public void PublicCloudContracts_DoNotExposeApiKey()
    {
        Assert.DoesNotContain(
            typeof(CloudAuthorizationResponse).GetProperties(),
            property => property.Name.Contains("ApiKey", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(CloudTranslationJobResponse).GetProperties(),
            property => property.Name.Contains("ApiKey", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(CloudTranslationJobApiResponse).GetProperties(),
            property => property.Name.Contains("ApiKey", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LegacyAuthorizeEndpoint_IsGone()
    {
        var controller = new CloudAccessController(null!)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext(),
            },
        };

        var result = Assert.IsType<ObjectResult>(controller.Authorize().Result);
        Assert.Equal(StatusCodes.Status410Gone, result.StatusCode);
    }
}
