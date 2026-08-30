using Microsoft.AspNetCore.DataProtection;

namespace TOOL_VIETSUB.Cloud.Translation;

public sealed class CloudTranslationPayloadProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector(
        "TOOL_VIETSUB.CloudTranslationPayload.v1");

    public string Protect(string json) => _protector.Protect(json);

    public string Unprotect(string protectedJson) => _protector.Unprotect(protectedJson);
}
