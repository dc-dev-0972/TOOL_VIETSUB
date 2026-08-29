using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TOOL_VIETSUB.Auth;
using TOOL_VIETSUB.Showcase;

namespace TOOL_VIETSUB.Pages.Admin;

[Authorize(
    AuthenticationSchemes = WebAdminAuthenticationDefaults.Scheme,
    Roles = "ADMIN")]
[RequestFormLimits(MultipartBodyLengthLimit = ShowcaseMediaOptions.MaximumRequestBytes)]
[RequestSizeLimit(ShowcaseMediaOptions.MaximumRequestBytes)]
public sealed class ShowcaseModel(
    ShowcaseService showcaseService,
    IOptions<ShowcaseMediaOptions> mediaOptions) : PageModel
{
    [BindProperty]
    public UploadInput Upload { get; set; } = new();

    [BindProperty]
    public EditInput Edit { get; set; } = new();

    public IReadOnlyList<ShowcaseCategory> Categories => ShowcaseCatalog.Categories;

    public IReadOnlyList<ShowcaseAdminVideo> Videos { get; private set; } = [];

    public bool SchemaReady { get; private set; } = true;

    public long MaxVideoMegabytes => mediaOptions.Value.MaxVideoBytes / 1024 / 1024;

    public long MaxPosterMegabytes => mediaOptions.Value.MaxPosterBytes / 1024 / 1024;

    [TempData]
    public string? SuccessMessage { get; set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostUploadAsync(CancellationToken cancellationToken)
    {
        ValidateUpload();
        if (!ModelState.IsValid)
        {
            await LoadAsync(cancellationToken);
            return Page();
        }
        if (!TryGetActorAdminId(out var actorAdminId)) return Challenge(WebAdminAuthenticationDefaults.Scheme);

        try
        {
            await using var videoStream = Upload.VideoFile!.OpenReadStream();
            await using var posterStream = Upload.PosterFile?.OpenReadStream();
            var videoId = await showcaseService.CreateAsync(
                actorAdminId,
                new ShowcaseUpload(
                    Upload.CategoryCode,
                    Upload.Title,
                    Upload.Description,
                    Upload.VideoFile.FileName,
                    videoStream,
                    Upload.VideoFile.Length,
                    posterStream,
                    Upload.PosterFile?.Length ?? 0,
                    Upload.SortOrder,
                    Upload.PublishNow),
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            SuccessMessage = Upload.PublishNow
                ? "Đã tải lên và publish video showcase."
                : "Đã tải video lên dưới dạng bản nháp.";
            return RedirectToPage(new { created = videoId });
        }
        catch (Exception exception) when (exception is InvalidOperationException or DbUpdateException)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            await LoadAsync(cancellationToken);
            return Page();
        }
        catch (UnauthorizedAccessException)
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
    }

    public async Task<IActionResult> OnPostUpdateAsync(CancellationToken cancellationToken)
    {
        ValidateEdit();
        if (!ModelState.IsValid)
        {
            await LoadAsync(cancellationToken);
            return Page();
        }
        if (!TryGetActorAdminId(out var actorAdminId)) return Challenge(WebAdminAuthenticationDefaults.Scheme);

        try
        {
            await showcaseService.UpdateMetadataAsync(
                actorAdminId,
                Edit.VideoId,
                new ShowcaseMetadataUpdate(
                    Edit.CategoryCode,
                    Edit.Title,
                    Edit.Description,
                    Edit.SortOrder,
                    Edit.RowVersion),
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            SuccessMessage = "Đã lưu thông tin video showcase.";
            return RedirectToPage();
        }
        catch (Exception exception) when (exception is InvalidOperationException or DbUpdateException)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            await LoadAsync(cancellationToken);
            return Page();
        }
        catch (UnauthorizedAccessException)
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
    }

    public Task<IActionResult> OnPostPublishAsync(Guid id, CancellationToken cancellationToken) =>
        ExecuteActionAsync(
            id,
            "Đã publish video. Video cũ trong cùng nhóm đã được ẩn.",
            (actor, videoId) => showcaseService.PublishAsync(
                actor,
                videoId,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken),
            cancellationToken);

    public Task<IActionResult> OnPostHideAsync(Guid id, CancellationToken cancellationToken) =>
        ExecuteActionAsync(
            id,
            "Đã ẩn video khỏi landing page.",
            (actor, videoId) => showcaseService.HideAsync(
                actor,
                videoId,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken),
            cancellationToken);

    public Task<IActionResult> OnPostDeleteAsync(Guid id, CancellationToken cancellationToken) =>
        ExecuteActionAsync(
            id,
            "Đã xoá video và file media liên quan.",
            (actor, videoId) => showcaseService.DeleteAsync(
                actor,
                videoId,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken),
            cancellationToken);

    private async Task<IActionResult> ExecuteActionAsync(
        Guid videoId,
        string successMessage,
        Func<Guid, Guid, Task> action,
        CancellationToken cancellationToken)
    {
        if (videoId == Guid.Empty)
        {
            ModelState.AddModelError(string.Empty, "Video showcase không hợp lệ.");
            await LoadAsync(cancellationToken);
            return Page();
        }
        if (!TryGetActorAdminId(out var actorAdminId)) return Challenge(WebAdminAuthenticationDefaults.Scheme);
        try
        {
            await action(actorAdminId, videoId);
            SuccessMessage = successMessage;
            return RedirectToPage();
        }
        catch (Exception exception) when (exception is InvalidOperationException or DbUpdateException)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            await LoadAsync(cancellationToken);
            return Page();
        }
        catch (UnauthorizedAccessException)
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            Videos = await showcaseService.GetAdminVideosAsync(cancellationToken);
            SchemaReady = true;
        }
        catch (ShowcaseSchemaUnavailableException exception)
        {
            SchemaReady = false;
            Videos = [];
            ModelState.AddModelError(string.Empty, exception.Message);
        }
    }

    private void ValidateUpload()
    {
        if (!ShowcaseCatalog.TryGet(Upload.CategoryCode, out _))
            ModelState.AddModelError("Upload.CategoryCode", "Hãy chọn đúng nhóm showcase.");
        ValidateText(Upload.Title, 120, "Upload.Title", "Hãy nhập tiêu đề tối đa 120 ký tự.");
        ValidateText(Upload.Description, 500, "Upload.Description", "Hãy nhập mô tả tối đa 500 ký tự.");
        if (Upload.VideoFile is null || Upload.VideoFile.Length <= 0)
            ModelState.AddModelError("Upload.VideoFile", "Hãy chọn file video MP4 hoặc WebM.");
        else if (Upload.VideoFile.Length > mediaOptions.Value.MaxVideoBytes)
            ModelState.AddModelError("Upload.VideoFile", $"Video không được vượt quá {MaxVideoMegabytes} MB.");
        if (Upload.PosterFile is { Length: > 0 } && Upload.PosterFile.Length > mediaOptions.Value.MaxPosterBytes)
            ModelState.AddModelError("Upload.PosterFile", $"Ảnh đại diện không được vượt quá {MaxPosterMegabytes} MB.");
        if (Upload.SortOrder is < 0 or > 10_000)
            ModelState.AddModelError("Upload.SortOrder", "Thứ tự phải từ 0 đến 10000.");
    }

    private void ValidateEdit()
    {
        if (Edit.VideoId == Guid.Empty) ModelState.AddModelError("Edit.VideoId", "Video không hợp lệ.");
        if (!ShowcaseCatalog.TryGet(Edit.CategoryCode, out _))
            ModelState.AddModelError("Edit.CategoryCode", "Nhóm showcase không hợp lệ.");
        ValidateText(Edit.Title, 120, "Edit.Title", "Hãy nhập tiêu đề tối đa 120 ký tự.");
        ValidateText(Edit.Description, 500, "Edit.Description", "Hãy nhập mô tả tối đa 500 ký tự.");
        if (Edit.SortOrder is < 0 or > 10_000)
            ModelState.AddModelError("Edit.SortOrder", "Thứ tự phải từ 0 đến 10000.");
        if (string.IsNullOrWhiteSpace(Edit.RowVersion))
            ModelState.AddModelError("Edit.RowVersion", "Thiếu phiên bản dữ liệu video.");
    }

    private void ValidateText(string? value, int maximumLength, string key, string error)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > maximumLength)
            ModelState.AddModelError(key, error);
    }

    private bool TryGetActorAdminId(out Guid actorAdminId) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out actorAdminId);

    public sealed class UploadInput
    {
        public string CategoryCode { get; set; } = ShowcaseCatalog.Ocr;
        public string Title { get; set; } = "Thuật toán OCR tối ưu";
        public string Description { get; set; } = "Nhận diện nhanh, ghép câu trọn nghĩa và canh đúng mốc vào/ra.";
        public IFormFile? VideoFile { get; set; }
        public IFormFile? PosterFile { get; set; }
        public int SortOrder { get; set; } = 10;
        public bool PublishNow { get; set; }
    }

    public sealed class EditInput
    {
        public Guid VideoId { get; set; }
        public string CategoryCode { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public int SortOrder { get; set; }
        public string RowVersion { get; set; } = string.Empty;
    }
}
