# KẾ HOẠCH TRIỂN KHAI QUÉT KÊNH VÀ TẢI TOÀN BỘ VIDEO BILIBILI

## 1. Thông tin tài liệu

- Dự án áp dụng: `ToolDowloader/BilibiliDownloader.sln`.
- Thành phần chính: ứng dụng Windows WinForms `BilibiliDownloader.WinForms`.
- Ngày lập kế hoạch: 29/08/2026.
- Loại tài liệu: kế hoạch kỹ thuật và phân rã task triển khai.
- Trạng thái: chỉ lập kế hoạch, chưa triển khai mã nguồn.
- Phạm vi mặc định: nâng cấp downloader độc lập, chưa tích hợp tự động vào ứng dụng `TOOL_VIETSUB_APP`.
- Đối tượng sử dụng: Product Owner, developer, tester và người nghiệm thu.

## 2. Kết luận điều hành

Mục tiêu của đợt triển khai là mở rộng tool từ mô hình “nhập một URL BV và tải một video” thành mô hình “nhập URL kênh hoặc UID, quét toàn bộ danh mục video công khai của kênh, lựa chọn nội dung cần tải và tải theo hàng đợi có khả năng phục hồi”.

Kết quả mong muốn gồm hai chế độ cùng tồn tại:

1. **Tải một video**: giữ nguyên nghiệp vụ đang có để không làm gián đoạn người dùng hiện tại.
2. **Tải theo kênh**: quét toàn bộ video công khai, hỗ trợ video nhiều phần, chống tải trùng, tiếp tục công việc sau khi mở lại app và đồng bộ các video mới ở lần quét sau.

Việc “tải toàn bộ video của kênh” trong tài liệu này được hiểu là:

- Lấy tất cả video công khai mà API Bilibili trả về cho kênh tại thời điểm quét.
- Duyệt hết các trang/cursor hợp lệ thay vì chỉ lấy trang đầu.
- Với video nhiều phần, nhận diện và tải đầy đủ từng phần `p=1`, `p=2`, ... nếu người dùng chọn tải toàn bộ.
- Không vượt qua đăng nhập, CAPTCHA, DRM, paywall hoặc giới hạn khu vực.
- Không tự động xóa file đã tải nếu video sau đó biến mất khỏi kênh.

## 3. Hiện trạng hệ thống

### 3.1. Khả năng hiện có

Downloader hiện đã có:

- Phân tích URL video dạng `https://www.bilibili.com/video/BVxxxxxxxxxx`.
- Hỗ trợ tham số phần video `?p=n`.
- Lấy metadata và danh sách DASH stream.
- Chọn chất lượng video.
- Tải video và audio song song.
- Tải phân đoạn đối với file lớn.
- Retry, backup URL và làm mới URL media đã hết hạn.
- Ghép video/audio bằng FFmpeg.
- Hàng đợi tải với giới hạn số tác vụ đồng thời.
- Lưu lịch sử và cấu hình trong SQLite cục bộ.
- Đánh dấu tác vụ đang chạy là `Interrupted` khi app khởi động lại.

### 3.2. Giới hạn hiện tại

Downloader chưa có:

- Bộ phân giải URL kênh hoặc UID.
- Client lấy hồ sơ và danh sách video của kênh.
- Vòng lặp phân trang/cursor cho danh mục video.
- Catalog video theo kênh.
- Chế độ chọn tất cả hoặc lọc hàng loạt.
- Chống trùng dựa trên `BVID + PageNumber`.
- Đồng bộ chỉ các video mới.
- Checkpoint của phiên quét.
- Hàng đợi bền vững sau khi app đóng.
- Resume file tải dở qua lần khởi động mới.
- Cơ chế kiểm soát tốc độ riêng cho request quét metadata.
- Giao diện theo dõi tiến độ quét kênh.

### 3.3. Ranh giới với app TOOL_VIETSUB

`ToolDowloader` hiện là solution độc lập, không nằm trong `TOOL_VIETSUB.slnx` và không gọi server TOOL_VIETSUB. Trong phạm vi kế hoạch này:

- Video vẫn được tải về thư mục cục bộ do người dùng chọn.
- Người dùng vẫn nhập file MP4 vào TOOL_VIETSUB bằng thao tác chọn file.
- Không sửa database nghiệp vụ của TOOL_VIETSUB.
- Không thêm WebView bridge giữa hai ứng dụng.
- Tích hợp “tải xong tự động tạo/nhập vào dự án vietsub” được xem là giai đoạn tùy chọn sau khi downloader theo kênh đã ổn định.

## 4. Mục tiêu và phạm vi

### 4.1. Mục tiêu bắt buộc

- Nhận URL kênh Bilibili hoặc UID hợp lệ.
- Hiển thị thông tin cơ bản của kênh trước khi quét sâu.
- Quét đủ danh mục video công khai qua toàn bộ phân trang.
- Ghi nhận từng video và từng phần của video nhiều phần.
- Cho phép chọn tất cả, bỏ chọn, chọn theo bộ lọc.
- Ước lượng số video, số phần và dung lượng khi có dữ liệu.
- Đưa nội dung đã chọn vào hàng đợi tải hiện có.
- Không tải trùng nội dung đã hoàn tất, trừ khi người dùng yêu cầu tải lại.
- Duy trì tiến độ quét và kế hoạch tải qua lần đóng/mở app.
- Hỗ trợ quét lại để phát hiện video mới.
- Giữ tương thích với luồng tải một URL hiện tại.

### 4.2. Mục tiêu chất lượng

- Không khóa UI khi quét kênh lớn.
- Có thể dừng quét và hủy tải rõ ràng.
- Không tạo lượng request quá dày tới Bilibili.
- Không mất lịch sử khi app đóng bất thường.
- Không ghi đè file đã tồn tại.
- Không tải nhầm URL ngoài miền CDN được cho phép.
- Lỗi một video không làm thất bại toàn bộ kênh.
- Trạng thái hiển thị phải phản ánh đúng trạng thái bền vững trong database.

### 4.3. Ngoài phạm vi phiên bản đầu

- Tải video riêng tư hoặc yêu cầu đăng nhập.
- Bypass CAPTCHA, DRM, paywall hoặc giới hạn khu vực.
- Quét TikTok, YouTube, Facebook, Douyin hoặc nền tảng khác.
- Theo dõi kênh chạy nền theo lịch khi app không mở.
- Tự động upload video lên server TOOL_VIETSUB.
- Tự động tạo dự án vietsub cho từng video.
- Điều khiển downloader từ xa qua web.
- Tải livestream hoặc ghi hình livestream.
- Xóa đồng bộ file local khi chủ kênh xóa video.

## 5. Định nghĩa nghiệp vụ

### 5.1. Kênh

Một kênh được nhận diện bằng định danh ổn định của Bilibili, không lấy tên hiển thị làm khóa chính vì tên có thể thay đổi.

Thông tin cần lưu tối thiểu:

- Remote channel ID/UID.
- URL chuẩn hóa.
- Tên kênh gần nhất.
- Ảnh đại diện nếu có.
- Thời điểm quét gần nhất.
- Trạng thái lần quét gần nhất.
- Số video/phần đã phát hiện.
- Checkpoint hoặc cursor gần nhất nếu hợp đồng API hỗ trợ.

### 5.2. Video và phần video

- `BVID` nhận diện video.
- `PageNumber` nhận diện từng phần của video nhiều phần.
- Khóa nghiệp vụ đề xuất: `BVID + PageNumber`.
- Một video một phần có `PageNumber = 1`.
- Mỗi phần có thể trở thành một download item độc lập để retry và phục hồi riêng.
- Metadata ở catalog chỉ phục vụ lựa chọn và lập kế hoạch; URL DASH phải được phân giải lại khi tác vụ thực sự chạy vì URL media có thời hạn.

### 5.3. Các chế độ quét

1. **Quét toàn bộ**
   - Duyệt từ đầu đến cuối danh mục công khai.
   - Dùng cho lần thêm kênh đầu tiên hoặc khi người dùng yêu cầu làm mới đầy đủ.

2. **Đồng bộ video mới**
   - Duyệt từ video mới nhất.
   - Dừng an toàn khi đã gặp vùng dữ liệu đã biết theo quy tắc được kiểm thử.
   - Không được bỏ sót video do ghim bài, thay đổi thứ tự hoặc video được đăng lại.

3. **Quét lại lỗi/thiếu metadata**
   - Chỉ xử lý các item chưa có đủ thông tin hoặc lần trước thất bại.

### 5.4. Quy tắc chống trùng

- Không tạo hai catalog item cho cùng `ChannelId + BVID + PageNumber`.
- Không tạo hai tác vụ tải đang hoạt động cho cùng `BVID + PageNumber + chất lượng/định dạng`.
- Item đã `Completed` được mặc định đánh dấu “Đã tải”.
- Nếu file trong lịch sử không còn trên ổ đĩa, hiển thị “Thiếu file” và cho phép tải lại.
- Người dùng có thể chọn “Tải lại” để tạo output mới; không ghi đè file cũ.
- Kênh đổi tên không làm mất liên kết với catalog cũ.

## 6. Luồng người dùng mục tiêu

### 6.1. Lần đầu quét kênh

1. Người dùng mở tab “Tải theo kênh”.
2. Nhập URL kênh hoặc UID.
3. Bấm “Kiểm tra kênh”.
4. Tool xác thực đầu vào và hiển thị tên/UID kênh.
5. Người dùng bấm “Quét toàn bộ”.
6. UI hiển thị số trang đã quét, số video và số phần đã phát hiện.
7. Danh sách được cập nhật theo batch, không chờ tới khi quét xong toàn bộ.
8. Người dùng lọc/chọn nội dung.
9. Chọn chất lượng mặc định, thư mục và quy tắc đặt tên.
10. Tool tính kế hoạch tải và cảnh báo về dung lượng nếu có thể ước lượng.
11. Người dùng xác nhận.
12. Các item hợp lệ được ghi bền vững và đưa vào hàng đợi.

### 6.2. Đồng bộ lần sau

1. Người dùng chọn một kênh đã lưu.
2. Bấm “Kiểm tra video mới”.
3. Tool quét tăng dần và so sánh với catalog.
4. UI hiển thị số item mới, đã biết, đã tải và lỗi.
5. Người dùng chọn chỉ tải item mới hoặc chọn thủ công.

### 6.3. Mở lại app sau gián đoạn

1. App khởi tạo SQLite và đọc các scan/download plan chưa kết thúc.
2. Item đang chạy trước đó chuyển thành `Interrupted` hoặc `WaitingForResume`.
3. UI hiển thị phiên chưa hoàn tất.
4. Người dùng có thể “Tiếp tục”, “Thử lại lỗi” hoặc “Hủy kế hoạch”.
5. Tool kiểm tra lại file tạm và URL media trước khi tiếp tục.

## 7. Kiến trúc đề xuất

```mermaid
flowchart LR
    UI[WinForms Channel UI]
    Parser[Channel Input Parser]
    Scanner[Channel Scan Orchestrator]
    Api[Bilibili Channel API Adapter]
    Catalog[(SQLite Channel Catalog)]
    Planner[Download Plan Builder]
    Queue[Durable Download Queue]
    Resolver[Existing Video Resolver]
    Transfer[Existing Download Service]
    FFmpeg[FFmpeg Merge]
    Files[Local MP4 Files]

    UI --> Parser
    Parser --> Scanner
    Scanner --> Api
    Scanner --> Catalog
    Catalog --> Planner
    UI --> Planner
    Planner --> Queue
    Queue --> Resolver
    Resolver --> Transfer
    Transfer --> FFmpeg
    FFmpeg --> Files
    Queue --> Catalog
```

Nguyên tắc quan trọng:

- Scanner chỉ lập catalog, không trực tiếp tải media.
- Planner chuyển lựa chọn người dùng thành các download item cụ thể.
- Download worker tiếp tục tái sử dụng resolver, HTTP downloader và FFmpeg hiện có.
- Database là nguồn sự thật cho scan session và kế hoạch tải.
- UI chỉ quan sát trạng thái và gửi command, không giữ trạng thái nghiệp vụ duy nhất trong memory.

## 8. Thiết kế thành phần dự kiến

### 8.1. Domain layer

Dự kiến bổ sung các model/enum độc lập với UI:

- `BilibiliChannelIdentity`.
- `BilibiliChannelVideoSummary`.
- `BilibiliChannelPage` hoặc `BilibiliChannelCursorPage`.
- `ChannelCatalogItem`.
- `ChannelScanSession`.
- `ChannelScanStatus`.
- `ChannelDownloadPlan`.
- `ChannelDownloadPlanItem`.
- `ChannelDownloadPlanStatus`.
- `CatalogDownloadState`.

Các trạng thái quét tối thiểu:

```text
Created
ResolvingChannel
Scanning
Paused
Completed
Cancelled
Failed
Interrupted
```

Các trạng thái item tải tối thiểu:

```text
Discovered
Selected
Queued
Resolving
Downloading
Merging
Completed
Failed
Cancelled
Interrupted
SkippedDuplicate
MissingOutput
```

### 8.2. Application layer

Dự kiến bổ sung các abstraction:

- Parser chuẩn hóa URL kênh/UID.
- Resolver lấy nhận diện và thông tin kênh.
- Client lấy từng trang danh mục video.
- Scan service điều phối phân trang, retry, checkpoint và progress.
- Catalog service thực hiện upsert/chống trùng.
- Selection service áp dụng filter và chọn item.
- Download plan builder tạo kế hoạch ổn định từ catalog.
- Resume coordinator khôi phục scan/download plan sau khi mở app.
- Rate-limit policy dành riêng cho metadata API.

Các service hiện có nên được tái sử dụng:

- `IBilibiliService` để phân giải lại từng BVID khi tải.
- `IQualitySelectionService` để chọn chất lượng.
- `IDownloadService` cho tải và ghép media.
- `IFileService` cho đường dẫn và tên file an toàn.
- `IHistoryService` cho lịch sử tác vụ tải.

### 8.3. Infrastructure layer

Cần có adapter riêng cho API kênh thay vì nhồi logic vào `BilibiliClient` hiện tại. Adapter chịu trách nhiệm:

- Xây request theo hợp đồng API đã được khảo sát và kiểm thử.
- Áp dụng request signing hợp lệ nếu API công khai yêu cầu.
- Giới hạn kích thước response.
- Parse response phòng thủ trước trường bị thiếu/đổi kiểu.
- Chuẩn hóa lỗi API thành mã lỗi nội bộ.
- Nhận diện 401/403/412/429/5xx và không retry mù quáng.
- Không tự xử lý CAPTCHA hoặc vượt kiểm soát truy cập.

Scanner chịu trách nhiệm:

- Duyệt pagination/cursor với giới hạn vòng lặp.
- Phát hiện cursor/page lặp vô hạn.
- Loại trùng video ghim hoặc video xuất hiện lại giữa các trang.
- Ghi từng batch xuống SQLite.
- Báo tiến độ sau mỗi batch.
- Cho phép hủy bằng `CancellationToken`.
- Tiếp tục từ checkpoint khi hợp đồng phân trang cho phép an toàn.

### 8.4. WinForms layer

Giao diện đề xuất gồm hai tab hoặc hai chế độ rõ ràng:

- “Một video”.
- “Theo kênh”.

Màn hình theo kênh cần có:

- Ô URL kênh/UID.
- Nút kiểm tra kênh.
- Thẻ thông tin kênh.
- Nút quét toàn bộ, kiểm tra video mới, dừng quét.
- Thanh tiến độ và bộ đếm trang/video/phần.
- Danh sách ảo hóa hoặc phân trang UI để không render hàng nghìn control cùng lúc.
- Checkbox lựa chọn.
- Bộ lọc trạng thái, từ khóa, ngày đăng và khoảng số lượng.
- Chọn chất lượng mặc định.
- Chọn tải tất cả phần hay chỉ phần đã chọn.
- Tùy chọn bỏ qua item đã tải.
- Nút lập kế hoạch và bắt đầu tải.
- Khu vực hiển thị cảnh báo dung lượng.
- Nút tiếp tục phiên bị gián đoạn.

Không nên tạo một WinForms control vật lý cho mọi video nếu kênh có hàng nghìn item. Cần dùng virtual mode, paging hoặc data grid có virtualization.

## 9. Kế hoạch dữ liệu và migration

### 9.1. Các bảng đề xuất

#### `Channels`

- `Id`: khóa nội bộ.
- `RemoteChannelId`: UID ổn định, unique.
- `CanonicalUrl`.
- `DisplayName`.
- `AvatarUrl`.
- `LastScanStartedAtUtc`.
- `LastScanCompletedAtUtc`.
- `LastScanStatus`.
- `CreatedAtUtc`.
- `UpdatedAtUtc`.

#### `ChannelScanSessions`

- `Id`.
- `ChannelId`.
- `Mode`: Full/Incremental/Repair.
- `Status`.
- `NextPageOrCursor`.
- `PagesScanned`.
- `VideosDiscovered`.
- `PartsDiscovered`.
- `NewItems`.
- `DuplicateItems`.
- `StartedAtUtc`.
- `CompletedAtUtc`.
- `ErrorCode`.
- `ErrorMessage`.

#### `ChannelCatalogItems`

- `Id`.
- `ChannelId`.
- `Bvid`.
- `PageNumber`.
- `Title`.
- `PartTitle`.
- `PublishedAtUtc` nếu API cung cấp.
- `DurationSeconds` nếu API cung cấp.
- `ThumbnailUrl`.
- `SourceUrl`.
- `CatalogState`.
- `LastSeenAtUtc`.
- `LastDownloadJobId` nullable.
- `CompletedOutputPath` nullable.
- `CreatedAtUtc`.
- `UpdatedAtUtc`.

Unique index bắt buộc:

```text
(ChannelId, Bvid, PageNumber)
```

#### `ChannelDownloadPlans`

- `Id`.
- `ChannelId`.
- `Status`.
- `RequestedQuality`.
- `OutputDirectory`.
- `SkipCompleted`.
- `TotalItems`.
- `CompletedItems`.
- `FailedItems`.
- `CreatedAtUtc`.
- `StartedAtUtc`.
- `CompletedAtUtc`.

#### `ChannelDownloadPlanItems`

- `Id`.
- `PlanId`.
- `CatalogItemId`.
- `DownloadJobId` nullable.
- `Status`.
- `AttemptCount`.
- `LastErrorCode`.
- `LastErrorMessage`.
- `UpdatedAtUtc`.

Unique index bắt buộc:

```text
(PlanId, CatalogItemId)
```

### 9.2. Chiến lược migration

Hiện database được tạo bằng `EnsureCreated`. Trước khi thêm schema mới cần chọn và kiểm thử một trong hai hướng:

1. Chuyển sang EF Core migrations có baseline rõ ràng; đây là hướng ưu tiên cho khả năng nâng cấp lâu dài.
2. Nếu chưa thể chuyển ngay, dùng migration runner có version table và script SQLite idempotent.

Yêu cầu bắt buộc:

- Backup database trước migration.
- Migration có thể chạy lại an toàn sau khi app bị tắt giữa chừng.
- Không làm mất `DownloadHistories` và `AppSettings` hiện có.
- Có test nâng cấp từ database phiên bản hiện tại.
- Có thông báo rõ nếu migration thất bại.
- Không tự xóa database để “sửa” lỗi migration.

## 10. Chiến lược API Bilibili

API liên quan tới kênh là phụ thuộc bên ngoài có thể thay đổi. Không nên bắt đầu bằng việc hard-code endpoint chưa xác minh.

Task khảo sát phải xác nhận:

- Những dạng URL kênh cần hỗ trợ.
- Cách ánh xạ URL sang UID ổn định.
- Hợp đồng lấy thông tin kênh.
- Hợp đồng lấy danh mục video.
- Kiểu phân trang: page number, offset hay cursor.
- Kích thước trang hợp lệ.
- Trường nhận diện video, tiêu đề, ngày đăng, thời lượng và ảnh bìa.
- Cách nhận diện video nhiều phần mà không gọi quá nhiều request.
- Yêu cầu ký request nếu có.
- Hành vi khi kênh không tồn tại, bị ẩn hoặc giới hạn truy cập.
- Mã phản hồi khi rate limit/anti-bot.

Đầu ra của task khảo sát phải là:

- Tài liệu hợp đồng response đã ẩn dữ liệu nhạy cảm.
- Fixture JSON tối thiểu cho unit/integration test.
- Bảng ánh xạ mã lỗi bên ngoài sang `AppErrorCode` nội bộ.
- Quyết định retry/backoff cho từng nhóm lỗi.
- Bằng chứng quét thử một kênh nhỏ và một kênh nhiều trang trong môi trường kiểm thử được cho phép.

## 11. Chiến lược tải và phục hồi

### 11.1. Tái sử dụng download pipeline

Mỗi catalog item sau khi được chọn sẽ tạo request cho pipeline hiện có. Tại thời điểm chạy:

1. Phân giải lại URL video `BV.../?p=n`.
2. Chọn stream theo chất lượng của plan.
3. Tạo output path duy nhất.
4. Tải video/audio.
5. Ghép FFmpeg.
6. Cập nhật `DownloadHistory`, plan item và catalog item trong một chuỗi trạng thái nhất quán.

### 11.2. Backpressure

- Không đẩy hàng chục nghìn item vào channel memory cùng lúc.
- Database giữ danh sách plan item; worker chỉ nạp một cửa sổ nhỏ các item `Queued`.
- Tôn trọng `MaximumConcurrentDownloads` hiện có.
- Quét metadata và tải media dùng hai giới hạn đồng thời khác nhau.
- Người dùng có thể tiếp tục quét trong khi tải, nhưng writer database phải tránh tranh chấp kéo dài.

### 11.3. Resume bền vững

Resume cần được chia thành hai mức:

1. **Resume kế hoạch**
   - Sau khi app mở lại, item chưa hoàn tất được đưa về trạng thái có thể tiếp tục.
   - Không tạo duplicate history/job.

2. **Resume byte-level**
   - Bảo toàn file `.part`, segment và metadata ETag/Last-Modified nếu phù hợp.
   - Không xóa temp khi trạng thái là Interrupted và người dùng còn muốn tiếp tục.
   - Nếu remote file thay đổi, xóa phần tạm không tương thích và tải lại an toàn.
   - Sau khi Completed hoặc người dùng chọn hủy vĩnh viễn mới cleanup theo policy.

## 12. Quy tắc thư mục và tên file

Cấu trúc mặc định đề xuất:

```text
<DownloadRoot>/
└── <Tên kênh> [<UID>]/
    ├── <Ngày đăng> - <BVID> - <Tên video>.mp4
    └── <Tên video> [P02] - <Tên phần>.mp4
```

Yêu cầu:

- Tên thư mục và file phải đi qua `IFileService.SanitizeFileName`.
- UID/BVID được giữ trong tên hoặc metadata để truy vết và chống nhầm file.
- Tên kênh thay đổi không được tự di chuyển thư mục cũ khi chưa có xác nhận.
- Có quy tắc xử lý đường dẫn Windows quá dài.
- Không ghi đè file cũ.
- Có thể cấu hình một trong các template tên file đã kiểm thử; chưa cho nhập template tự do ở MVP nếu chưa có validator.
- Với video nhiều phần, mỗi phần có hậu tố rõ ràng.

## 13. Hiệu năng và giới hạn tải

### 13.1. Quét metadata

- Mặc định chỉ 1 request quét tại một thời điểm cho mỗi kênh.
- Có khoảng nghỉ nhỏ có jitter giữa các trang.
- Backoff lũy tiến đối với lỗi tạm thời.
- Tôn trọng `Retry-After` khi server cung cấp.
- Dừng hoặc chuyển sang `Paused` khi gặp 412/429 lặp lại.
- Không retry vô hạn.
- Mỗi response có giới hạn dung lượng.
- Có giới hạn an toàn về số trang và số item; khi vượt cần yêu cầu người dùng xác nhận tiếp tục.

### 13.2. Danh sách lớn

- Ghi catalog theo batch.
- Không giữ toàn bộ response JSON sống trong memory.
- UI dùng truy vấn phân trang hoặc virtualization.
- Search/filter ưu tiên thực hiện qua SQLite khi catalog lớn.
- Chỉ tải thumbnail cho item đang hiển thị; có cache và giới hạn dung lượng.
- Không phân giải DASH stream của mọi video trong lúc quét; chỉ phân giải khi chuẩn bị tải.

### 13.3. Tải media

- Giữ giới hạn tải đồng thời 1–4.
- Không tăng `ParallelSegmentCount` tự động chỉ vì có nhiều video.
- Dự toán dung lượng trước plan nếu metadata đủ; nếu không đủ phải ghi rõ “ước lượng chưa đầy đủ”.
- Có cảnh báo khi tổng dung lượng dự kiến lớn hơn dung lượng trống trừ vùng an toàn.

## 14. Bảo mật và tuân thủ

- Chỉ cho phép HTTPS.
- URL kênh phải qua parser và allowlist hostname.
- URL media tiếp tục qua `SafeRemoteUriValidator`.
- Rà soát và xử lý khoảng trống DNS validation–connection để giảm DNS rebinding/TOCTOU.
- Không log URL media có token/query nhạy cảm đầy đủ.
- Không lưu cookie hoặc thông tin đăng nhập trong phiên bản public-only.
- Không gửi dữ liệu catalog tới server TOOL_VIETSUB.
- Không tự động tải nội dung ngoài lựa chọn của người dùng.
- Trước khi tải toàn kênh phải hiển thị số lượng và yêu cầu xác nhận.
- UI và README phải nhắc người dùng chỉ tải nội dung họ được phép sử dụng.
- FFmpeg provisioning tiếp tục dùng host allowlist, phiên bản pin và SHA-256.

## 15. Logging và khả năng chẩn đoán

Mỗi phiên quét cần có `ScanSessionId`; mỗi kế hoạch có `PlanId`; mỗi lượt tải có `JobId`.

Log cần có:

- Kênh/UID đã chuẩn hóa, nhưng không log secret.
- Bắt đầu/kết thúc phiên quét.
- Page/cursor index và số item nhận được.
- Số item mới, trùng và được cập nhật.
- Lý do dừng phân trang.
- Retry count, loại lỗi và thời gian backoff.
- Bắt đầu/hoàn tất/tạm dừng plan.
- Tổng Completed/Failed/Skipped.
- Hoạt động phục hồi sau khi mở lại app.
- Migration version và kết quả migration.

Không log:

- Toàn bộ response production nếu có dữ liệu không cần thiết.
- URL DASH đầy đủ chứa query có thời hạn.
- Cookie, token hoặc header xác thực.

## 16. Chiến lược kiểm thử

### 16.1. Unit test

- Parser URL kênh hợp lệ.
- UID thuần hợp lệ.
- Từ chối HTTP, host giả, IP literal, userinfo và port lạ.
- Chuẩn hóa nhiều dạng URL kênh về cùng UID.
- Parse response kênh đầy đủ.
- Parse response thiếu trường không làm crash ngoài kiểm soát.
- Phân trang trả trang rỗng.
- Phân trang trả cursor lặp.
- Video ghim xuất hiện trùng giữa nhiều trang.
- Video nhiều phần tạo đúng số catalog item.
- Upsert catalog idempotent.
- Chống trùng theo `ChannelId + BVID + PageNumber`.
- Filter theo từ khóa/ngày/trạng thái.
- Lập plan bỏ qua item Completed.
- Lập plan cho phép tải lại MissingOutput.
- Quality fallback khi chất lượng mong muốn không tồn tại.
- Tên thư mục/file an toàn và không vượt giới hạn.
- State transition hợp lệ/không hợp lệ.
- Backoff và giới hạn retry.
- Hủy quét cập nhật đúng trạng thái.

### 16.2. Persistence test

- Tạo database mới.
- Migration từ database hiện tại có Settings và History.
- Mở lại app giữa lúc scan.
- Mở lại app giữa lúc plan đang chạy.
- Không nhân đôi catalog sau khi chạy lại cùng fixture.
- Không nhân đôi plan item khi command bị gửi hai lần.
- Mark Interrupted đúng item, không ảnh hưởng Completed.
- File output bị xóa bên ngoài chuyển thành MissingOutput.
- Tranh chấp đọc/ghi giữa scanner và worker không tạo `database is locked` kéo dài.

### 16.3. Integration test với HTTP giả lập

- Kênh một trang.
- Kênh nhiều trang.
- Kênh có video nhiều phần.
- Response 429 kèm `Retry-After`.
- Response 412/403 không retry vô hạn.
- 5xx tạm thời rồi thành công.
- Timeout giữa trang và resume từ checkpoint.
- Cursor lặp để kiểm tra vòng lặp an toàn.
- Metadata thay đổi giữa hai lần quét.
- Video bị xóa/ẩn giữa scan và download.
- URL DASH hết hạn và được resolve lại.

### 16.4. UI test/manual test

- Kênh nhỏ dưới 10 video.
- Kênh trung bình vài trăm video.
- Dataset giả lập hàng chục nghìn item để kiểm tra UI virtualization.
- Chọn tất cả/bỏ chọn/lọc.
- Dừng quét và tiếp tục.
- Đóng app khi đang quét.
- Đóng app khi đang tải.
- Retry riêng một item thất bại.
- Thay đổi tên kênh.
- Đổi thư mục output.
- Ổ đĩa gần đầy.
- FFmpeg chưa được cài.

### 16.5. Live integration test

Live test phải là opt-in bằng biến môi trường, không chạy mặc định trong unit test thông thường.

Tập kiểm thử tối thiểu:

- Một kênh công khai nhỏ do đội dự án kiểm soát hoặc được phép dùng.
- Một kênh có nhiều trang.
- Một video nhiều phần.
- Một tình huống chất lượng cao không khả dụng khi không đăng nhập.

Không commit response chứa token/cookie. Fixture phải được làm sạch trước khi đưa vào repository.

## 17. Tiêu chí nghiệm thu chức năng

### AC-01: Nhận diện kênh

- Nhập URL/UID hợp lệ hiển thị đúng kênh.
- Đầu vào không hợp lệ trả thông báo rõ, không gửi request tùy tiện.

### AC-02: Quét toàn bộ

- Với fixture nhiều trang, mọi video được phát hiện đúng một lần.
- Phiên chỉ `Completed` sau khi đã có điều kiện dừng phân trang hợp lệ.

### AC-03: Video nhiều phần

- Video có N phần tạo đúng N catalog item.
- Người dùng có thể tải tất cả hoặc chọn từng phần.

### AC-04: Chống trùng

- Quét lại cùng dữ liệu không tăng số catalog item.
- Bấm bắt đầu hai lần không tạo hai job hoạt động cho cùng item.

### AC-05: Đồng bộ tăng dần

- Lần quét sau phát hiện video mới.
- Video cũ không bị tải lại mặc định.

### AC-06: Phục hồi

- Sau khi đóng app bất ngờ, phiên/plan vẫn hiển thị.
- Người dùng có thể tiếp tục hoặc hủy.
- Item Completed không bị chạy lại.

### AC-07: Ổn định UI

- Quét dataset lớn không làm UI đứng hoặc mất khả năng bấm Dừng.
- Tiến độ cập nhật có giới hạn tần suất, không flood UI thread.

### AC-08: Lỗi cục bộ

- Một video lỗi không làm dừng toàn bộ plan.
- Tổng kết hiển thị rõ Completed/Failed/Skipped.

### AC-09: File output

- File MP4 hoàn tất có kích thước lớn hơn 0.
- Tên file không ghi đè và truy vết được về BVID/phần.

### AC-10: Tương thích ngược

- Luồng nhập một URL BV, chọn chất lượng và tải vẫn hoạt động như trước.

## 18. Phân rã task triển khai

Ước lượng dưới đây là tương đối cho một developer đã quen codebase, chưa bao gồm thời gian chờ xác minh thay đổi từ API Bilibili.

### T0 — Khóa phạm vi và tiêu chí nghiệm thu

- Ưu tiên: P0.
- Ước lượng: 0,5 ngày.
- Phụ thuộc: không.

Công việc:

- Xác nhận các dạng URL kênh được hỗ trợ ở MVP.
- Xác nhận “full video” có bao gồm mọi phần hay xuất một file gộp nhiều phần; mặc định kế hoạch là mỗi phần một MP4.
- Xác nhận quy tắc thư mục và tên file.
- Xác nhận chất lượng mặc định.
- Xác nhận giới hạn an toàn khi kênh quá lớn.
- Khóa các AC trong mục 17.

Đầu ra:

- Scope được phê duyệt.
- Danh sách use case và acceptance test cố định cho MVP.

### T1 — Khảo sát hợp đồng API kênh

- Ưu tiên: P0.
- Ước lượng: 1–2 ngày.
- Phụ thuộc: T0.

Công việc:

- Xác minh URL/UID và endpoint phù hợp tại thời điểm triển khai.
- Xác minh pagination/cursor và request signing nếu có.
- Thu thập fixture đã làm sạch.
- Phân loại lỗi, rate limit và anti-bot.
- Kiểm tra kênh nhỏ, nhiều trang và video nhiều phần.
- Ghi quyết định kỹ thuật bằng ADR hoặc tài liệu contract.

Gate:

- Không bắt đầu code scanner production nếu chưa có contract test và điều kiện dừng phân trang đáng tin cậy.

### T2 — Thiết kế domain và state machine

- Ưu tiên: P0.
- Ước lượng: 1 ngày.
- Phụ thuộc: T0, thông tin đầu vào từ T1.

Công việc:

- Định nghĩa identity kênh, catalog item, scan session và download plan.
- Chốt unique key và transition hợp lệ.
- Thiết kế DTO progress theo batch.
- Thiết kế mã lỗi public rõ ràng.

Đầu ra:

- Model/state diagram được review.
- Không phụ thuộc WinForms trong Domain/Application.

### T3 — Migration và persistence catalog

- Ưu tiên: P0.
- Ước lượng: 2–3 ngày.
- Phụ thuộc: T2.

Công việc:

- Thiết lập chiến lược schema version/migration.
- Thêm bảng và index.
- Xây repository/service upsert catalog theo batch.
- Lưu scan checkpoint và plan item.
- Backup và khôi phục khi migration lỗi.
- Viết persistence test từ database phiên bản hiện tại.

Gate:

- Không nối UI trước khi migration và idempotency test đạt.

### T4 — Channel parser và API adapter

- Ưu tiên: P0.
- Ước lượng: 1,5–2 ngày.
- Phụ thuộc: T1, T2.

Công việc:

- Parser URL/UID an toàn.
- Channel profile resolver.
- Page/cursor API client.
- Response size limit và defensive parsing.
- Error mapping, timeout và logging đã làm sạch.
- Unit test bằng fixture.

### T5 — Scan orchestrator

- Ưu tiên: P0.
- Ước lượng: 2–3 ngày.
- Phụ thuộc: T3, T4.

Công việc:

- Full scan.
- Incremental scan.
- Repair scan.
- Batch upsert.
- Checkpoint.
- Hủy/tạm dừng/phục hồi.
- Duplicate/cursor-loop guard.
- Rate limiter và backoff.
- Progress throttling để bảo vệ UI.

### T6 — Selection và download plan builder

- Ưu tiên: P0.
- Ước lượng: 1–2 ngày.
- Phụ thuộc: T3, T5.

Công việc:

- Filter và chọn item.
- Expand video nhiều phần.
- Bỏ qua Completed.
- Nhận diện MissingOutput.
- Tạo plan idempotent.
- Dự toán dung lượng.
- Xác nhận plan lớn trước khi enqueue.

### T7 — Durable queue và resume

- Ưu tiên: P0.
- Ước lượng: 2–3 ngày.
- Phụ thuộc: T3, T6.

Công việc:

- Nạp plan item theo cửa sổ thay vì toàn bộ vào memory.
- Liên kết plan item với download job/history.
- Khôi phục item Interrupted.
- Tách cleanup Completed/Cancelled khỏi Interrupted.
- Resume partial/segment có xác minh ETag/Last-Modified.
- Đảm bảo một item lỗi không chặn plan.
- Tổng hợp trạng thái plan.

### T8 — Giao diện tải theo kênh

- Ưu tiên: P0.
- Ước lượng: 2–3 ngày.
- Phụ thuộc: T5, T6, contract T7 ổn định.

Công việc:

- Thêm chế độ/tab theo kênh.
- Thông tin kênh và scan controls.
- Virtualized/paged catalog list.
- Filter, checkbox và select all có semantics rõ.
- Progress quét và tổng kết.
- Plan confirmation và disk warning.
- Resume/retry controls.
- Accessibility, keyboard và thông báo lỗi.

### T9 — Hardening bảo mật và tải lớn

- Ưu tiên: P1 nhưng bắt buộc trước release.
- Ước lượng: 1–2 ngày.
- Phụ thuộc: T4–T8.

Công việc:

- Rà soát SSRF/DNS rebinding.
- Rà soát redirect, hostname và logging URL.
- Stress test catalog lớn.
- Kiểm tra database contention.
- Kiểm tra shutdown khi scanner/worker đang hoạt động.
- Kiểm tra đường dẫn dài và dung lượng ổ đĩa.
- Kiểm tra retry storm/rate-limit.

### T10 — Regression và live integration test

- Ưu tiên: P0 trước release.
- Ước lượng: 2–3 ngày.
- Phụ thuộc: T4–T9.

Công việc:

- Chạy toàn bộ unit/integration test.
- Bổ sung test luồng một video hiện có.
- Chạy live test opt-in trên kênh được phép.
- Test cài mới và nâng cấp database cũ.
- Test đóng/mở app giữa scan/download.
- Lập báo cáo kết quả và lỗi còn lại.

### T11 — Đóng gói và phát hành có kiểm soát

- Ưu tiên: P1.
- Ước lượng: 1 ngày.
- Phụ thuộc: T10 đạt gate.

Công việc:

- Tăng version.
- Publish Win-x64 từ source mới nhất.
- Xác minh artifact không dùng bản build cũ.
- Smoke test trên máy sạch.
- Cập nhật README và third-party notice nếu cần.
- Release notes và hướng dẫn rollback.

### Tổng ước lượng

- MVP đầy đủ: khoảng 16–23 ngày công cho một developer quen dự án.
- Có thể tách release làm hai mốc:
  - Mốc A: quét kênh + chọn + tải trong phiên hiện tại.
  - Mốc B: durable queue + resume bền vững + incremental sync hoàn chỉnh.
- Tuy nhiên không nên phát hành đại trà Mốc A nếu chưa bảo đảm chống trùng và không mất trạng thái sau sự cố.

## 19. Thứ tự triển khai và gate chất lượng

```text
T0 Scope
  ↓
T1 API contract
  ↓
T2 Domain/state
  ↓
T3 Persistence ─────┐
  ↓                 │
T4 API adapter      │
  ↓                 │
T5 Scanner ◄────────┘
  ↓
T6 Plan builder
  ↓
T7 Durable queue/resume
  ↓
T8 UI
  ↓
T9 Hardening
  ↓
T10 Regression/live test
  ↓
T11 Publish
```

Gate bắt buộc:

- Gate 1: contract API và fixture được review.
- Gate 2: migration không mất dữ liệu và upsert idempotent.
- Gate 3: scanner không lặp vô hạn và có thể hủy.
- Gate 4: plan không tạo job trùng.
- Gate 5: đóng/mở app không chạy lại Completed.
- Gate 6: regression luồng tải một video đạt.
- Gate 7: artifact publish được tạo từ commit đã nghiệm thu.

## 20. Ma trận rủi ro

### R1 — API Bilibili thay đổi hoặc yêu cầu ký request

- Mức độ: cao.
- Xác suất: cao theo thời gian.
- Giảm thiểu: adapter tách biệt, fixture contract test, error mapping, live test opt-in và không hard-code logic vào UI.

### R2 — Rate limit/anti-bot khi quét kênh lớn

- Mức độ: cao.
- Xác suất: trung bình–cao.
- Giảm thiểu: tốc độ thấp mặc định, jitter, `Retry-After`, pause thay vì retry storm, checkpoint và resume.

### R3 — Kênh quá lớn làm đứng UI hoặc đầy memory

- Mức độ: cao.
- Xác suất: trung bình.
- Giảm thiểu: batch persistence, virtualization, truy vấn phân trang, không resolve DASH khi scan.

### R4 — Download trùng gây tốn băng thông/ổ đĩa

- Mức độ: cao.
- Xác suất: cao nếu thiếu idempotency.
- Giảm thiểu: unique index, plan idempotent, kiểm tra job active và trạng thái file.

### R5 — Database migration làm mất lịch sử

- Mức độ: rất cao.
- Xác suất: thấp–trung bình.
- Giảm thiểu: backup, migration versioned, test nâng cấp database thật đã sao chép và rollback.

### R6 — App đóng giữa lúc tải làm mất partial

- Mức độ: trung bình–cao.
- Xác suất: trung bình.
- Giảm thiểu: durable state, cleanup policy theo trạng thái, resume metadata và kiểm tra remote file.

### R7 — Dung lượng ước tính sai

- Mức độ: trung bình.
- Xác suất: trung bình.
- Giảm thiểu: ghi rõ estimate, preflight từng job, chừa vùng an toàn, kiểm tra actual bytes.

### R8 — CDN hợp lệ mới bị allowlist từ chối

- Mức độ: trung bình.
- Xác suất: trung bình.
- Giảm thiểu: log hostname đã làm sạch, cập nhật allowlist có kiểm thử; không nới thành allow-all.

### R9 — Published EXE không khớp source

- Mức độ: cao.
- Xác suất: hiện hữu nếu dùng artifact cũ.
- Giảm thiểu: clean publish trong pipeline, ghi commit/version vào About và kiểm tra artifact tại release gate.

## 21. Kế hoạch rollback

- Feature theo kênh phải có khả năng tắt bằng cấu hình/feature flag trong giai đoạn đầu.
- Chế độ tải một video không phụ thuộc scanner mới.
- Trước migration phải tạo bản sao database có timestamp.
- Nếu migration thất bại, app dừng phần tính năng mới và hướng dẫn dùng bản backup; không xóa database.
- Nếu API kênh thay đổi, vô hiệu hóa quét kênh nhưng vẫn giữ download một video.
- Catalog và plan mới không được làm thay đổi ý nghĩa dữ liệu lịch sử cũ.
- Release package trước phải được giữ để rollback binary, đi kèm quy tắc tương thích schema rõ ràng.

## 22. Deliverable cuối cùng

- Bộ parser và resolver kênh.
- API adapter có contract test.
- Catalog SQLite có migration an toàn.
- Full/incremental/repair scanner.
- Chống trùng và download plan builder.
- Durable queue và resume.
- Giao diện tải theo kênh có virtualization.
- Unit, persistence, integration và live test opt-in.
- Tài liệu sử dụng và giới hạn pháp lý.
- Artifact Win-x64 mới từ đúng commit.
- Báo cáo nghiệm thu theo AC-01 đến AC-10.

## 23. Definition of Done

Một task chỉ được coi là hoàn tất khi:

- Mã đã được review.
- Có test tương ứng với happy path và lỗi chính.
- Không làm hỏng luồng tải một video.
- Không để warning/error mới chưa giải thích trong build/test.
- Database migration được kiểm thử từ bản hiện tại.
- Cancellation và shutdown được kiểm thử.
- Log không chứa dữ liệu nhạy cảm.
- UI không bị khóa với dataset lớn.
- Tài liệu được cập nhật.
- Acceptance criteria liên quan có bằng chứng đạt.

Toàn bộ feature chỉ được coi là hoàn tất khi:

- AC-01 đến AC-10 đều đạt.
- Live test được chạy trong môi trường được phép.
- Kênh nhiều trang và video nhiều phần tải thành công.
- Quét lại không tạo trùng.
- Mở lại app không chạy lại item Completed.
- Artifact phát hành khớp source/version đã nghiệm thu.

## 24. Hướng mở rộng sau MVP

Sau khi downloader theo kênh ổn định mới cân nhắc:

- Tự động theo dõi kênh theo lịch.
- Export catalog CSV/JSON.
- Rule tải theo từ khóa hoặc thời gian đăng.
- Giới hạn chỉ tải N video mới nhất.
- Preset chất lượng theo từng kênh.
- Nút “Mở trong TOOL_VIETSUB”.
- Tự động tạo dự án vietsub từ file đã tải.
- Kết nối downloader với app chính qua command/IPC có xác thực phạm vi.
- Hỗ trợ nền tảng khác bằng provider interface riêng, không trộn logic Bilibili.

## 25. Trạng thái tại thời điểm lập kế hoạch

- Chưa sửa file `.cs`, `.csproj`, `.json`, database hoặc UI.
- Chưa gọi API Bilibili để quét kênh.
- Chưa build hoặc chạy test trong bước lập kế hoạch này.
- Chưa thay đổi executable hiện có.
- File này chỉ là tài liệu định hướng và phân rã công việc để chờ phê duyệt triển khai.

## 26. Cập nhật kết quả triển khai ngày 29/08/2026

Mục 25 ở trên là mốc lịch sử lúc lập kế hoạch. Sau khi được phê duyệt triển khai, trạng thái hiện tại như sau.

### 26.1. Thành phần đã triển khai

- Hoàn thành parser nhận UID và URL kênh Bilibili hợp lệ.
- Hoàn thành resolver lấy hồ sơ kênh, danh sách video phân trang và danh sách phần của từng video.
- Hoàn thành ký WBI cho API danh sách video, cache khóa ký và xử lý mã/HTTP rate limit.
- Hoàn thành ba chế độ quét `Full`, `Incremental`, `Repair` trên cùng catalog idempotent.
- Hoàn thành checkpoint phiên quét; thao tác Dừng hoặc đóng app đánh dấu `Interrupted` để quét tiếp.
- Hoàn thành catalog SQLite cho kênh, phiên quét, video/phần video, download plan và plan item.
- Hoàn thành nâng schema SQLite tại chỗ bằng câu lệnh idempotent, không xóa lịch sử tải cũ.
- Hoàn thành chống trùng theo khóa kênh + BVID + số phần.
- Hoàn thành durable download plan, cửa sổ backpressure và phục hồi job bằng `JobId` ổn định.
- Hoàn thành bỏ qua file đã tải còn tồn tại; nếu record Completed nhưng file mất thì đánh dấu `MissingOutput`.
- Hoàn thành giữ partial khi app dừng để tiếp tục; hủy chủ động vẫn đi theo luồng dọn temp.
- Hoàn thành giao diện WinForms “Tải theo kênh”: tự nhận URL kênh tại ô chính, nhập URL/UID, chọn chế độ, quét/dừng, lọc, chọn item, tải toàn bộ kênh hoặc tải phần đã chọn.
- Hoàn thành phiên fingerprint công khai ẩn danh cho WBI archive; phiên chỉ nằm trong bộ nhớ và không sử dụng cookie đăng nhập.
- Danh sách kết quả sử dụng `VirtualMode`; công việc quét/tải chạy bất đồng bộ ngoài UI thread.
- Hoàn thành hardening địa chỉ media: chỉ HTTPS, chặn địa chỉ private/loopback và ghim IP đã kiểm tra vào lúc kết nối để giảm rủi ro DNS rebinding.
- Cập nhật tài liệu sử dụng, giới hạn API công khai, rate limit và trách nhiệm quyền nội dung.

### 26.2. Cấu hình vận hành mặc định

- Kích thước trang quét: 30 video.
- Nghỉ giữa các trang: 1.000 ms.
- Nghỉ giữa các request chi tiết video: 500 ms.
- Retry tối đa: 3 lần với exponential backoff và jitter; lỗi rate limit bắt đầu chờ 15 giây.
- Giới hạn an toàn: 10.000 trang và 100.000 catalog item cho một phiên.
- Cửa sổ download plan: tối đa 20 job được resolve/xếp hàng tại một thời điểm; download manager vẫn áp dụng mức song song riêng của app.

### 26.3. Bằng chứng kiểm thử

- `dotnet format --verify-no-changes`: đạt.
- Toàn bộ test Release: 118/118 đạt.
- Build solution Release: đạt, 0 warning, 0 error.
- Live contract kênh công khai: đạt; lấy được profile, trang video đầu tiên và phần video.
- Live regression phân tích một URL video: đạt.
- Persistence test bao phủ tạo schema mới, nâng database cũ, chạy initializer lặp lại và resume checkpoint.
- Test download coordinator bao phủ chống trùng, skip Completed, tạo job, cập nhật Completed và cờ giữ partial khi gián đoạn.
- Test SSRF/DNS bao phủ địa chỉ loopback, private, link-local và địa chỉ public hợp lệ.
- Test mapping xác nhận HTTP 412/429 của Bilibili được phân loại là `RateLimited` để scanner backoff/retry.

### 26.4. Artifact

- Đã publish bản self-contained `win-x64` tại `ToolDowloader/artifacts/publish/win-x64`.
- File chạy: `BilibiliDownloader.WinForms.exe`.
- SHA-256 tại thời điểm nghiệm thu: `F03087A0AD13FBE2F870A10D74ECE8A3EC6D38C7D72F89A06E90D6B5171BEDA9`.
- SHA-256 `BilibiliDownloader.WinForms.dll`: `E48DF3C2024DADFC524BA61B90ECDF35DEF5D9285D15BEC489D38D7484FB7375`.
- SHA-256 `BilibiliDownloader.Infrastructure.dll`: `E467DCECD2FA9AF2E60C048D658B0255AEA12BC24FF80EB769E3D70C1B386385`.
- SHA-256 `BilibiliDownloader.Application.dll`: `F3AD8C617C4BADE66A08278839CD7261929149A29F9237C4B635EF938814F119`.
- Artifact chứa cấu hình `ChannelScan` đúng với source đã kiểm thử.

### 26.5. Đối chiếu acceptance criteria

| Tiêu chí | Trạng thái | Bằng chứng chính |
|---|---|---|
| AC-01 Nhận diện kênh | Đạt | Parser test và resolver contract/live test |
| AC-02 Quét toàn bộ | Đạt ở mức tự động | Test fixture nhiều trang và điều kiện dừng phân trang |
| AC-03 Video nhiều phần | Đạt | Resolver/scan test tạo một catalog item cho mỗi phần |
| AC-04 Chống trùng | Đạt | Unique index, upsert test và kiểm tra active plan |
| AC-05 Đồng bộ tăng dần | Đạt ở mức core | Quét idempotent, item cũ không tạo lại; UI có chế độ Incremental |
| AC-06 Phục hồi | Đạt | Checkpoint, durable plan, stable `JobId`, startup interruption migration |
| AC-07 Ổn định UI | Đạt ở mức thiết kế/build | Async scan, cancellation và virtual grid; còn khuyến nghị smoke test thủ công với kênh rất lớn |
| AC-08 Lỗi cục bộ | Đạt | Trạng thái lỗi theo item, plan `CompletedWithErrors`, retry có giới hạn |
| AC-09 File output | Kế thừa pipeline đã kiểm thử | Unit/integration test pipeline đạt; live media download là opt-in và chưa chạy trong lượt nghiệm thu này |
| AC-10 Tương thích ngược | Đạt | Toàn bộ regression test và live analyze URL đơn đạt |

### 26.6. Việc xác nhận thủ công trước khi phân phối rộng

- Mở artifact trên máy Windows có desktop session và kiểm tra bố cục màn hình ở DPI 100%, 125% và 150%.
- Quét một kênh nhỏ do người kiểm thử có quyền sử dụng, chọn vài video/phần và xác nhận file MP4 thực tế.
- Đóng app giữa lúc đang tải, mở lại và xác nhận partial tiếp tục đúng trong môi trường thật.
- Chạy soak test với kênh lớn để đo RAM, thời gian quét và phản ứng của nút Dừng.
- Chỉ tải nội dung công khai mà người dùng có quyền tải; không có cơ chế vượt đăng nhập, DRM hoặc nội dung riêng tư.

### 26.7. Cập nhật luồng URL kênh ngày 30/08/2026

- URL `https://space.bilibili.com/642389251` được nhận diện là kênh ngay tại ô nhập chính.
- Khi người dùng bấm `PHÂN TÍCH / QUÉT`, app tự mở cửa sổ tải theo kênh, điền URL và bắt đầu quét.
- Nút điều hướng đã được nới rộng để hiển thị đầy đủ `Tải theo kênh`.
- Cửa sổ kênh có hai hành động riêng: `TẢI TOÀN BỘ KÊNH` và `TẢI VIDEO ĐÃ CHỌN`.
- `TẢI TOÀN BỘ KÊNH` lấy toàn bộ catalog tối đa 100.000 item, không phụ thuộc bộ lọc đang hiển thị.
- Bổ sung phiên fingerprint công khai `buvid3`/`buvid4` dùng chung với khóa WBI và archive request; không đọc hoặc lưu cookie đăng nhập.
- Kiểm tra hợp đồng công khai với UID `642389251` đã trả về 18 video trong lần request hợp lệ.
- Việc gọi live lặp lại liên tục sau đó kích hoạt `-352`/HTTP 412 từ Bilibili; cấu hình đã được hạ nhịp và tăng backoff thay vì tiếp tục gọi dồn.
### 26.8. Kết quả triển khai xử lý 412/-352

- Đã thêm `BilibiliRateLimitCoordinator` dùng chung cho toàn bộ request trong process; rate limit của một kênh không còn làm các kênh khác tiếp tục gọi dồn.
- Cooldown tăng dần 5 phút, 15 phút, tối đa 30 phút; trong cooldown app không gửi request và cho phép Dừng để tiếp tục từ checkpoint.
- Trạng thái cooldown được lưu bền trong bảng `BilibiliRateLimitStates`; khởi động lại app không lách cooldown và không làm mất session quét.
- Không invalidate fingerprint sau mỗi 412/-352; `buvid3`/`buvid4` được giữ ổn định, tránh tạo session mới liên tục.
- Parser đã chấp nhận URL có dấu nháy bao quanh (ví dụ URL copy từ tin nhắn), nhưng vẫn giữ validation HTTPS/domain nghiêm ngặt.
- Form tải theo kênh đã huỷ request khi đóng, không hiển dialog/cập nhật control sau khi dispose.
- Kiểm tra sau triển khai: `dotnet test BilibiliDownloader.sln --no-restore` đạt 121/121; `dotnet build BilibiliDownloader.sln --no-restore` đạt 0 warning, 0 error; `dotnet format ... --verify-no-changes` đạt.
- Artifact publish sau khi áp dụng cooldown: `ToolDowloader/artifacts/publish/win-x64/BilibiliDownloader.WinForms.exe`.
- SHA-256 artifact mới: `14E9163F5F70C93BD53A3A754EB738554D30844681DBFEE9D898C517EEF49E28`.
- SHA-256 artifact sau publish Release: EXE `14E9163F5F70C93BD53A3A754EB738554D30844681DBFEE9D898C517EEF49E28`; WinForms DLL `EE93C7D5F6DE9C32BFF5BEA89974BF602B1A6C8D19CE2DF8C95561B3DA029F9A`; Infrastructure DLL `273949AD299AB3B8B139D5D81247CADB15D9AD6DA06BA5D5ED4C700B384C5BF6`.
