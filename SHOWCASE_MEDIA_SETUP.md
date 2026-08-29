# Triển khai showcase video do Admin quản lý

## Nghiệp vụ

Landing page có năm nhóm cố định: `OCR`, `TRANSLATE`, `VOICE`, `CLEAN`, `BATCH`.
Admin có thể lưu nhiều video nháp/lịch sử trong mỗi nhóm, nhưng tại một thời điểm chỉ
có tối đa một video `PUBLISHED` của từng nhóm được hiển thị công khai. Publish video
mới sẽ tự chuyển video Published cũ trong cùng nhóm sang `HIDDEN`.

## Triển khai database

1. Backup database và xác minh schema hiện tại trước khi thay đổi.
2. Chạy `TOOL_VIETSUB_SHOWCASE_V10.sql` trên database test.
3. Kiểm tra bảng `dbo.marketing_showcase_videos`, các index và bản ghi version 10.
4. Smoke test upload/publish/phát video trên database test.
5. Chỉ sau khi các bước trên pass mới chạy cùng script trên production.

Script dùng transaction và `XACT_ABORT`; không chạy tự động khi server khởi động.

## Cấu hình lưu file

```json
"ShowcaseMedia": {
  "RootDirectory": "",
  "MaxVideoBytes": 524288000,
  "MaxPosterBytes": 5242880
}
```

Khi `RootDirectory` để trống, server lưu tại
`%LocalAppData%/TOOL_VIETSUB_SERVER/ShowcaseMedia`. Có thể dùng đường dẫn tuyệt đối
đến volume bền vững trong production. Tài khoản chạy server phải có quyền đọc/ghi/xoá
thư mục này. Nếu dùng reverse proxy, giới hạn request body của proxy phải lớn hơn tổng
giới hạn video và poster.

Sao lưu phải bao gồm cả database và toàn bộ thư mục media. Metadata trong database
không đủ để phục hồi video nếu thiếu thư mục này.

## Vận hành

- Đăng nhập tài khoản role `ADMIN`, mở `/Admin/Showcase`.
- Tải video MP4/WebM và ảnh đại diện JPEG/PNG/WebP tùy chọn.
- Chọn `Publish ngay` hoặc giữ ở trạng thái `DRAFT` để xem trước.
- Dùng `Publish`, `Ẩn`, hoặc `Xoá` trên thư viện video.
- Endpoint công khai chỉ phát media của video đang `PUBLISHED` và hỗ trợ HTTP Range.
- Endpoint xem trước bản nháp yêu cầu cookie Admin.

Server xác định loại file bằng chữ ký nội dung, áp giới hạn khi stream, kiểm tra độ dài,
tính SHA-256 và dùng tên file ngẫu nhiên. Không dùng tên hoặc MIME do trình duyệt gửi
làm đường dẫn lưu trữ.

## Rollback

Ẩn toàn bộ video Published để landing page trở về trạng thái “Video đang được cập nhật”.
Không xoá bảng hoặc thư mục media trong lúc rollback ứng dụng. Việc gỡ schema/data là
thao tác riêng, chỉ thực hiện sau khi đã backup và xác nhận không cần phục hồi.
