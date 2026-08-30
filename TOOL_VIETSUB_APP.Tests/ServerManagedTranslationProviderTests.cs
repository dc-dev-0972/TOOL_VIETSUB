using TOOL_VIETSUB_APP.Api;
using TOOL_VIETSUB_APP.Core;
using TOOL_VIETSUB_APP.Translation;
using TOOL_VIETSUB_APP.Usage;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class ServerManagedTranslationProviderTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "TOOL_VIETSUB_TESTS",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Translation_SubmitsServerProxyJob_AndNeverReceivesProviderCredential()
    {
        var paths = new AppPaths(_root);
        var workspace = new ProjectWorkspaceService(paths);
        var project = await workspace.CreateAsync(Guid.NewGuid(), "Managed Cloud proxy");
        var localJob = new LocalJob { JobType = "TRANSLATE_CLOUD" };
        project.Jobs.Add(localJob);
        await workspace.SaveAsync(project);

        var cueId = Guid.NewGuid();
        var gateway = new FakeCloudGateway(cueId);
        var provider = new ServerManagedTranslationProvider(
            gateway,
            workspace,
            project,
            TranslationProviders.Groq,
            "openai/gpt-oss-20b");
        provider.BindJob(localJob);

        var result = await provider.TranslateAsync(
            new TranslationSceneRequest(
                "Test",
                "en",
                "vi",
                string.Empty,
                string.Empty,
                string.Empty,
                [],
                [],
                [new TranslationCueInput(cueId, 0, 1800, "speaker_1", "Hello", true, 30)],
                TranslationPass.Translate),
            CancellationToken.None);

        Assert.Equal("Xin chào", Assert.Single(result.Items).TranslatedText);
        Assert.Equal(["create", "get"], gateway.Operations);
        Assert.Equal("Hello", Assert.Single(gateway.CreatedRequest!.Cues).OriginalText);
        var settlement = Assert.Single(localJob.CloudSettlements);
        Assert.Equal(gateway.TranslationJobId, settlement.TranslationJobId);
        Assert.Equal("SUCCEEDED", settlement.Status);
        Assert.Equal(500, settlement.ActualInputUnits + settlement.ActualOutputUnits);
        Assert.False(settlement.UsageWasEstimated);
    }

    private sealed class FakeCloudGateway(Guid cueId) : IDesktopCloudAccessGateway
    {
        public Guid TranslationJobId { get; } = Guid.NewGuid();

        public List<string> Operations { get; } = [];

        public CloudTranslationCreateApiRequest? CreatedRequest { get; private set; }

        public Task<CloudTranslationJobApiResponse> CreateTranslationAsync(
            CloudTranslationCreateApiRequest request,
            CancellationToken cancellationToken)
        {
            Operations.Add("create");
            CreatedRequest = request;
            return Task.FromResult(Response(request.RequestId, "QUEUED", items: null));
        }

        public Task<CloudTranslationJobApiResponse> GetTranslationAsync(
            Guid translationJobId,
            CancellationToken cancellationToken)
        {
            Operations.Add("get");
            Assert.Equal(TranslationJobId, translationJobId);
            return Task.FromResult(Response(
                CreatedRequest!.RequestId,
                "SUCCEEDED",
                [new CloudTranslationItemApiResponse(
                    cueId,
                    "Xin chào",
                    0.96,
                    [],
                    false,
                false)]));
        }

        public Task<CloudTranslationJobApiResponse> GetTranslationByRequestAsync(
            Guid requestId,
            CancellationToken cancellationToken) =>
            Task.FromResult(Response(requestId, "QUEUED", items: null));

        public Task<CloudTranslationJobApiResponse> CancelTranslationAsync(
            Guid translationJobId,
            CancellationToken cancellationToken) =>
            Task.FromResult(Response(CreatedRequest!.RequestId, "CANCELLED", items: null));

        private CloudTranslationJobApiResponse Response(
            Guid requestId,
            string status,
            IReadOnlyList<CloudTranslationItemApiResponse>? items) => new(
                TranslationJobId,
                requestId,
                status,
                TranslationProviders.Groq,
                "openai/gpt-oss-20b",
                1200,
                600,
                status == "SUCCEEDED" ? 420 : null,
                status == "SUCCEEDED" ? 80 : null,
                0,
                status == "SUCCEEDED" ? 1 : 0,
                0,
                status == "SUCCEEDED" ? "PROVIDER" : null,
                999_500,
                DateTime.UtcNow,
                status == "QUEUED" ? null : DateTime.UtcNow,
                status == "SUCCEEDED" ? DateTime.UtcNow : null,
                null,
                null,
                items,
                false);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
