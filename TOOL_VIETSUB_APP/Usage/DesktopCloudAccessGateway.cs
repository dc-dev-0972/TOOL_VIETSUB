using TOOL_VIETSUB_APP.Api;

namespace TOOL_VIETSUB_APP.Usage;

public interface IDesktopCloudAccessGateway
{
    Task<CloudTranslationJobApiResponse> CreateTranslationAsync(
        CloudTranslationCreateApiRequest request,
        CancellationToken cancellationToken);

    Task<CloudTranslationJobApiResponse> GetTranslationAsync(
        Guid translationJobId,
        CancellationToken cancellationToken);

    Task<CloudTranslationJobApiResponse> GetTranslationByRequestAsync(
        Guid requestId,
        CancellationToken cancellationToken);

    Task<CloudTranslationJobApiResponse> CancelTranslationAsync(
        Guid translationJobId,
        CancellationToken cancellationToken);
}

public sealed class DesktopCloudAccessGateway(AuthSessionManager auth) : IDesktopCloudAccessGateway
{
    public Task<CloudTranslationJobApiResponse> CreateTranslationAsync(
        CloudTranslationCreateApiRequest request,
        CancellationToken cancellationToken) =>
        auth.ExecuteAuthenticatedAsync(
            (api, token) => api.CreateCloudTranslationAsync(request, token),
            cancellationToken);

    public Task<CloudTranslationJobApiResponse> GetTranslationAsync(
        Guid translationJobId,
        CancellationToken cancellationToken) =>
        auth.ExecuteAuthenticatedAsync(
            (api, token) => api.GetCloudTranslationAsync(translationJobId, token),
            cancellationToken);

    public Task<CloudTranslationJobApiResponse> GetTranslationByRequestAsync(
        Guid requestId,
        CancellationToken cancellationToken) =>
        auth.ExecuteAuthenticatedAsync(
            (api, token) => api.GetCloudTranslationByRequestAsync(requestId, token),
            cancellationToken);

    public Task<CloudTranslationJobApiResponse> CancelTranslationAsync(
        Guid translationJobId,
        CancellationToken cancellationToken) =>
        auth.ExecuteAuthenticatedAsync(
            (api, token) => api.CancelCloudTranslationAsync(translationJobId, token),
            cancellationToken);
}
