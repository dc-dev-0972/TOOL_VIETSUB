# Báo cáo kiểm tra ổn định hệ thống

Ngày cập nhật: 2026-08-26 (Asia/Bangkok)

## Phạm vi

- Solution chính: `TOOL_VIETSUB.slnx`.
- Downloader độc lập: `ToolDowloader/BilibiliDownloader.sln`.
- Setup và updater hiện có được bảo toàn.
- Không áp dụng migration hoặc khởi động hosted services trên database thật.

## Trạng thái hiện tại

Source nghiệp vụ từ `SubVid.App`, `SubVid.App.Tests` và `SubVid.Server` đã được hợp nhất vào các project `TOOL_VIETSUB_*`. Đối chiếu theo file nguồn không còn file nào thiếu và solution chính không còn tham chiếu namespace/project `SubVid.*`.

Ba phát hiện HIGH trước đây đã được xử lý:

- Lệch source-of-truth: đã hợp nhất vào project chính.
- SQL tests tự dùng database thật: đã loại bỏ fallback; tests mặc định skipped và cần opt-in cùng database có tên chứa `TEST`.
- Thiếu schema V5–V9 mang tên TOOL_VIETSUB: đã bổ sung đủ script tương ứng.

## Kết quả xác minh

| Gate | Kết quả |
|---|---|
| Build Release `TOOL_VIETSUB.slnx` | PASS, 0 warning, 0 error |
| C# tests an toàn | PASS, 368 passed, 15 skipped, 0 failed |
| Frontend tests | PASS, 51/51 |
| TypeScript type-check | PASS |
| Desktop startup smoke | PASS, process ổn định sau 8 giây |
| Source parity SubVid → TOOL | PASS, thiếu 0 file |
| Stale namespace/reference `SubVid.*` | PASS, 0 reference biên dịch |
| `git diff --check` | PASS |
| HTTP server smoke trên DB test | CHƯA CHẠY |
| SQL integration trên DB test | CHƯA CHẠY, 15 tests skipped |
| Migration V5–V10 | CHƯA ÁP DỤNG |

## Setup, updater và showcase

- `TOOL_VIETSUB_SETUP` vẫn là project trong solution chính.
- `TOOL_VIETSUB_UPDATER` vẫn nằm bên trong `TOOL_VIETSUB_APP`.
- UI và native bridge `app:update:*` đã được giữ khi phục hồi giao diện nâng cao.
- Update API, release manifest, chữ ký và package download vẫn được giữ.
- Showcase video, media storage và trang Admin vẫn được giữ; Showcase đã được đưa vào Admin layout mới.

## Database và test SQL

Đã có chuỗi script `TOOL_VIETSUB_V1.sql` đến `TOOL_VIETSUB_SHOWCASE_V10.sql`, bao gồm các script phục hồi V5–V9.

SQL tests chỉ chạy khi có đủ:

- `TOOL_VIETSUB_ALLOW_SQL_TESTS=1`.
- `TOOL_VIETSUB_TEST_CONNECTION_STRING`.
- Tên database chứa `TEST`.

Không test nào còn tự đọc connection string production trong `appsettings.json`.

## Điều kiện trước khi phát hành production

1. Tạo database test cô lập.
2. Backup và chạy lần lượt migration V1–V10 trên database test.
3. Chạy 15 SQL integration tests.
4. Khởi động server với cấu hình test và smoke test login, project, quota, cloud, purchase, update và showcase.
5. Kiểm tra rollback migration và backup media.
6. Build/sign Setup bằng chứng thư phát hành thật.

## Dọn source cũ

Các thư mục `SubVid.*` vẫn được giữ làm nguồn rollback và chưa thuộc solution chính. Chỉ xoá sau khi người dùng xác nhận và sau khi database test/smoke test hoàn tất. Báo cáo chi tiết phục hồi nằm trong `SUBVID_RECOVERY_REPORT.md`.
