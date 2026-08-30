namespace TOOL_VIETSUB.Cloud.Translation;

public sealed class CloudTranslationProviderFactory(HttpClient httpClient)
{
    public ITranslationProvider Create(string providerCode, string apiKey, string modelId) =>
        TranslationProviders.Normalize(providerCode) switch
        {
            TranslationProviders.OpenAi => new OpenAiTranslationProvider(httpClient, apiKey, modelId),
            TranslationProviders.Gemini => new GeminiTranslationProvider(httpClient, apiKey, modelId),
            TranslationProviders.DeepSeek => new DeepSeekTranslationProvider(httpClient, apiKey, modelId),
            TranslationProviders.Groq => new GroqTranslationProvider(httpClient, apiKey, modelId),
            _ => throw new TranslationProviderException(
                "CLOUD_PROVIDER_UNSUPPORTED",
                "Nhà cung cấp Cloud chưa được hỗ trợ.",
                retryable: false),
        };
}
