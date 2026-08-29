# Báo cáo phục hồi nghiệp vụ SubVid

Ngày thực hiện: 2026-08-26 (Asia/Bangkok)

## Kết quả

Các source nghiệp vụ trong `SubVid.App`, `SubVid.App.Tests` và `SubVid.Server` đã được hợp nhất vào ba project chính tương ứng:

- `SubVid.App` → `TOOL_VIETSUB_APP`
- `SubVid.App.Tests` → `TOOL_VIETSUB_APP.Tests`
- `SubVid.Server` → `TOOL_VIETSUB`

Đối chiếu theo đường dẫn source sau hợp nhất:

- Desktop app: 152 file nguồn, thiếu 0 file trong project đích.
- Tests: 61 file nguồn, thiếu 0 file trong project đích.
- Server: 156 file nguồn, thiếu 0 file trong project đích.

`TOOL_VIETSUB.slnx` không tham chiếu project hoặc namespace `SubVid.*`. Updater, Setup, Showcase và release API hiện có được bảo toàn.

## Nghiệp vụ đã phục hồi

- Workspace/project persistence và lịch sử job.
- Batch Mode.
- Chọn vùng OCR, đọc frame FFmpeg, lọc frame trùng và ghép dòng OCR.
- ASR, dịch local/cloud và kiểm tra chất lượng.
- Lồng tiếng, timeline, checkpoint và khôi phục job.
- Nhạc nền, thumbnail timeline và export video.
- Dockable panel và layout workspace.
- Cloud credential, pool, quota, allocation và ledger.
- Purchase, SePay, webhook, đối soát và idempotency.
- Reset mật khẩu và các trang quản trị user/plan/purchase/cloud.

## Database

Đã tạo bộ script mang tên sản phẩm chính cho V5–V9:

- `TOOL_VIETSUB_PASSWORD_RESET_V5.sql`
- `TOOL_VIETSUB_CLOUD_QUOTA_V6.sql`
- `TOOL_VIETSUB_CLOUD_POOLS_V7.sql`
- `TOOL_VIETSUB_PURCHASES_V8.sql`
- `TOOL_VIETSUB_SEPAY_V9.sql`

`TOOL_VIETSUB_SHOWCASE_V10.sql` tiếp tục được giữ nguyên. Không script nào được áp dụng lên database thật trong task phục hồi này.

## An toàn test SQL

SQL integration tests không còn đọc connection string từ `TOOL_VIETSUB/appsettings.json`. Mặc định chúng được đánh dấu skipped.

Chỉ cho phép chạy khi đồng thời:

1. `TOOL_VIETSUB_ALLOW_SQL_TESTS=1`.
2. `TOOL_VIETSUB_TEST_CONNECTION_STRING` được cung cấp.
3. Tên database trong connection string chứa `TEST`.

## Xác minh

- Build Release `TOOL_VIETSUB.slnx`: PASS, 0 warning, 0 error.
- C# tests: 368 passed, 15 SQL tests skipped an toàn, 0 failed.
- Frontend: 51/51 tests passed.
- TypeScript app/node configuration: PASS.
- Desktop startup smoke: process còn hoạt động ổn định sau 8 giây.
- Source parity: thiếu 0 file.
- Stale compile namespace/reference `SubVid.*`: 0.

## Rollback

Snapshot trước hợp nhất được lưu ngoài workspace tại:

`D:\laptrinhweb\code_outsrc\TOOL_VIETSUB\_recovery\subvid-20260826-144913`

Snapshot gồm source SubVid, project TOOL trước merge, manifest SHA-256, Git status và patch của các thay đổi tracked.

## Việc chưa thực hiện có chủ đích

- Chưa xoá ba thư mục `SubVid.*`; chỉ nên xoá sau khi người dùng xác nhận và sau smoke test server trên database test V10.
- Chưa khởi động HTTP server với cấu hình hiện tại vì hosted services có thể ghi vào database thật.
- Chưa chạy 15 SQL integration tests do chưa có database test cô lập.
- Chưa áp dụng migration V5–V10 lên bất kỳ database nào.
