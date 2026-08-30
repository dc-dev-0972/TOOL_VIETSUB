# Kế hoạch chuyển Cloud API sang mô hình Server-managed Proxy

> Ngày lập kế hoạch: 2026-08-29  
> Cập nhật triển khai: 2026-08-29  
> Trạng thái: Đã hoàn thành luồng lõi Server-managed Proxy cho nghiệp vụ dịch Cloud  
> Phạm vi: Dịch phụ đề Cloud qua OpenAI, Gemini, DeepSeek và Groq

## 0. Kết quả triển khai

Đã hoàn thành trong mã nguồn và database hiện tại:

- Desktop tạo job, polling kết quả và khôi phục theo `RequestId`; không còn xin API key hệ thống.
- Server kiểm tra tài khoản/gói/model, giữ quota, chọn credential, giải mã key và trực tiếp gọi Provider.
- Job bền vững có idempotency, trạng thái, worker lease, payload/kết quả mã hóa và chính sách lỗi `UNKNOWN`.
- Usage thực tế hoặc ước tính an toàn được chốt vào ledger; số dư token trả về Desktop sau settlement.
- Endpoint cấp key cũ `POST /api/v1/cloud/authorize` đã bị khóa bằng `410 Gone`.
- Có rate limit tạo job, giới hạn job đồng thời, giới hạn payload và công tắc `CloudTranslation:Enabled`.
- Admin có trang `/Admin/CloudTranslations` để theo dõi hàng đợi, lỗi, Provider và token.
- Migration `TOOL_VIETSUB_CLOUD_TRANSLATION_PROXY_V13.sql` đã được áp dụng trên database local; schema hiện tại là V13.
- Build thành công, 369 test pass, 0 test fail; 19 integration test SQL được skip theo cơ chế bảo vệ database không phải TEST.

Việc vận hành cần thực hiện khi phát hành production:

- Chạy V13 trên database production trước khi bật worker.
- Chạy E2E với API key thật của từng Provider và kiểm tra số token đối soát.
- Bắt buộc cập nhật Desktop cũ trước cutover và xoay các system key từng có khả năng được cấp cho client.
- Theo dõi nhóm job `UNKNOWN` trong Admin để đối soát và điều chỉnh khi cần.

## 1. Mục tiêu

Chuyển luồng hiện tại:

```text
Desktop -> TOOL_VIETSUB Server xin quyền/API key -> Desktop gọi Provider
```

thành:

```text
Desktop -> TOOL_VIETSUB Server -> Provider
```

Kết quả bắt buộc:

- API key do hệ thống quản lý không bao giờ được trả về Desktop.
- Server là nguồn dữ liệu chính xác cho quyền sử dụng, token, request và chi phí.
- Mất kết nối Desktop không làm mất thông tin usage đã phát sinh tại Provider.
- Một yêu cầu gửi lại nhiều lần không tạo nhiều lượt gọi Provider ngoài ý muốn.
- Giữ lại được nghiệp vụ gói, quota, pool key, key riêng, ledger và tính lợi nhuận hiện có.
- Có lộ trình khóa Desktop cũ và xoay toàn bộ key từng được cấp về máy người dùng.

## 2. Phạm vi phiên bản đầu tiên

Bao gồm:

- Nghiệp vụ `TRANSLATION`.
- Provider: OpenAI, Gemini, DeepSeek và Groq.
- Request dạng job bền vững, Desktop có thể polling trạng thái.
- Token quota theo tháng đang có.
- Key `SHARED`, `DEDICATED` và shared fallback.
- Ghi usage, request, retry, chi phí và audit.
- Cập nhật Desktop để chỉ gọi TOOL_VIETSUB Server.
- Công cụ Admin theo dõi job, key, quota và lỗi Provider.

Chưa bao gồm trong phiên bản đầu:

- OCR Cloud, STT Cloud và TTS Cloud.
- Streaming token trực tiếp về Desktop.
- Cho Desktop gửi URL Provider, header hoặc system prompt tùy ý.
- Thay đổi toàn bộ token quota sang cơ chế credit thương mại mới.
- Proxy API tổng quát cho bên thứ ba.

## 3. Quyết định nghiệp vụ

- [x] Server sở hữu và cố định system prompt; Desktop chỉ gửi dữ liệu nghiệp vụ.
- [x] Luồng Cloud đang hoạt động chỉ dùng key hệ thống trên Server; kho BYOK cũ không còn được nối vào pipeline Cloud.
- [x] Token quota tiếp tục là một quỹ `LLM_TOKEN` chung cho mọi Provider trong giai đoạn đầu.
- [x] Giới hạn request được cấu hình tại `CloudTranslation`: 34 cue, 30 cue đích và 120.000 ký tự.
- [x] Giới hạn mặc định 4 job đang hoạt động/người dùng và 30 yêu cầu tạo job/phút/tài khoản; giới hạn chi tiết theo gói/key có thể bổ sung sau.
- [x] Kết quả mã hóa được giữ mặc định 24 giờ; request mã hóa được giữ trong bản ghi job phục vụ vận hành.
- [x] Trạng thái `UNKNOWN` chốt usage ước tính an toàn khi timeout/network có thể đã phát sinh chi phí.
- [x] Chỉ cho hủy job còn `QUEUED`, trước khi worker gọi Provider.
- [ ] Xác nhận Desktop cũ sẽ bị bắt buộc cập nhật trước khi tắt endpoint cấp key.

Khuyến nghị cho trạng thái `UNKNOWN`:

- Không hoàn token ngay.
- Giữ bản ghi để đối soát.
- Nếu Provider không có API đối soát, chốt usage ước tính với cờ `ESTIMATED` để tránh thất thoát tài nguyên.
- Admin có chức năng điều chỉnh sau khi có bằng chứng thực tế.

## 4. Kiến trúc đích

```text
Desktop App
   |
   | JWT + RequestId + project/job + provider/model + subtitle payload
   v
Cloud Translation API
   |
   +--> Auth/Entitlement/Plan Policy
   +--> Payload Validation/Rate Limit
   +--> Quota Reservation
   +--> Durable Job Store
   v
Cloud Translation Worker
   |
   +--> Credential Allocator
   +--> Prompt Builder thuộc Server
   +--> Provider Adapter
   +--> Response/Usage Normalizer
   +--> Usage Ledger + Financial Cost
   v
OpenAI / Gemini / DeepSeek / Groq
```

Nguyên tắc thiết kế:

- Controller không trực tiếp giữ logic Provider.
- Provider URL và cách xác thực được cố định trên Server.
- Job được lưu trước khi đưa vào hàng đợi.
- Worker có lease để khôi phục sau khi Server restart.
- Reservation, job, ledger và cost phải liên kết được với nhau.
- Response không chứa API key, fingerprint hoặc thông tin bí mật của credential.

## 5. Trạng thái nghiệp vụ

### 5.1. Trạng thái job

```text
RECEIVED
   -> QUEUED
   -> PROCESSING
      -> SUCCEEDED
      -> FAILED
      -> UNKNOWN

RECEIVED/QUEUED -> CANCELLED
```

Ý nghĩa:

- `RECEIVED`: Server đã nhận và lưu yêu cầu hợp lệ.
- `QUEUED`: Đã giữ quota và chờ Worker.
- `PROCESSING`: Worker đã lấy job và chuẩn bị/gọi Provider.
- `SUCCEEDED`: Đã có kết quả, usage và ledger.
- `FAILED`: Không phát sinh usage hoặc đã xử lý usage lỗi một cách xác định.
- `UNKNOWN`: Không chắc Provider đã xử lý hay chưa.
- `CANCELLED`: Hủy trước khi Provider bắt đầu xử lý.

### 5.2. Trạng thái quota reservation

Tiếp tục dùng:

```text
HELD -> COMMITTED
HELD -> RELEASED
HELD -> EXPIRED
```

Quy tắc liên kết:

- Job `QUEUED/PROCESSING` phải có reservation `HELD` còn hiệu lực.
- Job `SUCCEEDED` phải có reservation `COMMITTED` và đúng một ledger.
- Job `FAILED/CANCELLED` không phát sinh usage phải có reservation `RELEASED`.
- Job `UNKNOWN` không tự chuyển reservation sang `RELEASED`.

## 6. Hợp đồng API đề xuất

### Tạo yêu cầu dịch

```text
POST /api/v1/cloud/translations
```

Request chỉ chứa:

- `requestId`.
- `projectId`, `localJobId`.
- `providerCode`, `modelId`.
- Ngôn ngữ nguồn và đích.
- Các cue cần dịch và ngữ cảnh được cho phép.
- Tùy chọn dịch nằm trong allowlist của Server.

Response trả về:

- `translationJobId`.
- Trạng thái.
- Token đang giữ.
- Token còn lại.
- Thời gian dự kiến hết hạn.

### Lấy trạng thái/kết quả

```text
GET /api/v1/cloud/translations/{translationJobId}
```

Response có thể chứa:

- Trạng thái job.
- Kết quả các cue nếu thành công.
- Usage thực tế.
- Token còn lại.
- Mã lỗi an toàn nếu thất bại.

### Hủy job

```text
POST /api/v1/cloud/translations/{translationJobId}/cancel
```

Chỉ đảm bảo hủy khi job chưa gọi Provider.

### Số dư

```text
GET /api/v1/cloud/balance
```

Giữ tương thích với số dư `LLM_TOKEN` hiện có.

### Endpoint cũ

```text
POST /api/v1/cloud/authorize
```

- [ ] Đánh dấu legacy trong giai đoạn chuyển tiếp.
- [ ] Không dùng trong Desktop phiên bản mới.
- [ ] Tắt hoàn toàn sau khi bắt buộc cập nhật.
- [ ] Không tạo endpoint thay thế nào có trường `ApiKey` trong response.

## 7. Thiết kế dữ liệu

### 7.1. Bảng job dịch Cloud

- [ ] Tạo bảng lưu `translation_job_id`, `request_id`, `user_id`.
- [ ] Liên kết `project_id`, `local_job_id`, `reservation_id`.
- [ ] Lưu provider, model và operation.
- [ ] Lưu trạng thái, số lần thử và thời gian lease.
- [ ] Lưu request hash để phát hiện idempotency conflict.
- [ ] Lưu payload đã mã hóa hoặc payload tối thiểu cần cho Worker.
- [ ] Lưu kết quả đã mã hóa hoặc có thời hạn tự xóa.
- [ ] Lưu provider request ID, lỗi chuẩn hóa và thời điểm hoàn tất.
- [ ] Thêm `row_version` để chống ghi đè đồng thời.
- [ ] Tạo unique index `(user_id, request_id)`.
- [ ] Tạo index phục vụ Worker lấy job theo trạng thái và thời gian.

### 7.2. Tận dụng dữ liệu hiện có

- [ ] Giữ `service_plan_cloud_policies` để kiểm tra provider/model/quota.
- [ ] Giữ `cloud_provider_credentials` để quản lý key.
- [ ] Giữ `cloud_usage_reservations` để giữ hạn mức.
- [ ] Giữ `cloud_usage_ledger` để ghi usage và chi phí.
- [ ] Liên kết job mới tới reservation/ledger để truy vết đầy đủ.

### 7.3. Dữ liệu sức khỏe credential

- [ ] Thiết kế trạng thái cooldown cho key gặp `429`.
- [ ] Theo dõi lỗi liên tiếp theo key.
- [ ] Theo dõi số request đang chạy theo key.
- [ ] Có thời điểm cho phép thử lại.
- [ ] Chuyển key sang `ERROR` khi xác thực thất bại rõ ràng.
- [ ] Không tự tắt vĩnh viễn key chỉ vì lỗi mạng tạm thời.

## 8. Server Provider Gateway

- [ ] Định nghĩa interface chung cho yêu cầu dịch và kết quả chuẩn hóa.
- [ ] Chuyển logic OpenAI từ Desktop sang Server.
- [ ] Chuyển logic Gemini từ Desktop sang Server.
- [ ] Chuyển logic DeepSeek từ Desktop sang Server.
- [ ] Chuyển logic Groq từ Desktop sang Server.
- [ ] Server tự tạo system prompt và user prompt.
- [ ] Chuẩn hóa response về danh sách cue theo ID.
- [ ] Kiểm tra thiếu cue, trùng cue, sai schema và dữ liệu vượt giới hạn.
- [ ] Chuẩn hóa input/output/cached token và provider request ID.
- [ ] Không log Authorization header, API key hoặc response bí mật.

Quy tắc retry:

- [ ] Chỉ retry tự động với lỗi được xác định an toàn.
- [ ] Không retry mù khi timeout xảy ra sau khi request có thể đã tới Provider.
- [ ] Ghi lại từng attempt và chi phí có khả năng phát sinh.
- [ ] Tôn trọng `Retry-After` khi Provider trả `429`.
- [ ] Có circuit breaker theo Provider và credential.

## 9. Job Orchestration và quota

- [ ] Validate JWT, tài khoản, dự án và feature trước khi tạo job.
- [ ] Kiểm tra policy provider/model theo gói đang hoạt động.
- [ ] Ước tính token bằng logic do Server sở hữu.
- [ ] Tạo job và reservation trong cùng transaction.
- [ ] Khóa theo user để tránh nhiều request đồng thời vượt quota.
- [ ] Worker claim job bằng lease có thời hạn.
- [ ] Server restart phải lấy lại được job có lease hết hạn.
- [ ] Chọn key `DEDICATED` trước `SHARED`.
- [ ] Áp dụng priority, cooldown và giới hạn concurrency của key.
- [ ] Commit actual usage và cost trong transaction nhất quán.
- [ ] Release quota khi lỗi chắc chắn chưa phát sinh usage.
- [ ] Đưa trường hợp không chắc chắn sang `UNKNOWN`.
- [ ] Cleanup job/payload/result theo chính sách retention.

## 10. Cập nhật Desktop App

- [ ] Thay luồng `Authorize -> nhận ApiKey -> gọi Provider` bằng tạo Cloud translation job.
- [ ] Không tạo provider bằng API key của Server trong Desktop.
- [ ] Poll trạng thái với backoff hợp lý.
- [ ] Khôi phục polling khi mở lại project/app.
- [ ] Lưu `translationJobId` và `requestId` trong settlement cục bộ.
- [ ] Cho phép hủy khi Server xác nhận job chưa chạy.
- [ ] Hiển thị rõ lỗi gói, quota, provider, model và hệ thống.
- [ ] Không hiển thị hoặc lưu bất kỳ secret nào từ Server.
- [ ] Giữ đường dẫn local translation không phụ thuộc Server.
- [ ] Xác định riêng cách xử lý BYOK nếu nghiệp vụ này được giữ lại.

## 11. Trang Admin và vận hành

- [ ] Dashboard số job đang chờ, đang chạy, thành công, lỗi và unknown.
- [ ] Lọc theo user, provider, model, key và khoảng thời gian.
- [ ] Xem token input/output/cache, request, retry và chi phí.
- [ ] Xem key đang cooldown, lỗi hoặc hết khả năng phục vụ.
- [ ] Thiết lập giới hạn concurrency theo Provider/key.
- [ ] Thiết lập giới hạn chi phí ngày và tháng.
- [ ] Có kill switch cho từng Provider và toàn bộ Cloud translation.
- [ ] Có thao tác xử lý/điều chỉnh job `UNKNOWN` kèm audit.
- [ ] Hoàn thiện tạo pool và liên kết pool với gói trên Admin.
- [ ] Cảnh báo gói đang bật `SHARED` nhưng không có pool/key khả dụng.
- [ ] Cảnh báo gói `DEDICATED` không đủ key để cấp cho subscriber.

## 12. Bảo mật và riêng tư

- [ ] Xóa trường `ApiKey` khỏi mọi response mới.
- [ ] Kiểm tra source để bảo đảm không serialize credential ngoài Server.
- [ ] Cố định endpoint Provider, chặn URL tùy ý và SSRF.
- [ ] Giới hạn kích thước request, số cue, ký tự và token.
- [ ] Rate limit theo user, IP, gói và endpoint.
- [ ] Chặn user bị khóa ngay cả khi token JWT chưa hết hạn.
- [ ] Mã hóa payload nhạy cảm khi cần lưu cho durable worker.
- [ ] Thiết lập thời gian xóa nội dung và kết quả.
- [ ] Bảo vệ Data Protection key ring ổn định giữa các lần deploy.
- [ ] Audit thêm/sửa/probe/phân bổ/xoay API key.
- [ ] Kiểm tra log, telemetry và exception không chứa secret.
- [ ] Có quy trình xoay key không làm mất job đang chạy.

## 13. Kiểm thử bắt buộc

### Unit test

- [ ] Policy provider/model và quyền theo gói.
- [ ] Ước tính, giữ, commit và release token.
- [ ] Idempotency cùng `requestId`.
- [ ] Phát hiện cùng `requestId` nhưng payload khác.
- [ ] Chọn dedicated/shared/fallback đúng chính sách.
- [ ] Chuẩn hóa usage từng Provider.
- [ ] Công thức chi phí input/cache/output/request/retry.
- [ ] Chuẩn hóa lỗi và quy tắc retry.

### Integration test

- [ ] Transaction tạo job và reservation.
- [ ] Nhiều request đồng thời không giữ vượt quota.
- [ ] Worker lease và khôi phục sau restart.
- [ ] Một job chỉ tạo đúng một ledger.
- [ ] Commit lặp không trừ token hai lần.
- [ ] Job lỗi trước Provider được hoàn quota.
- [ ] Timeout không rõ kết quả chuyển `UNKNOWN`.
- [ ] Key disabled/error không được chọn.
- [ ] Shared pool phải liên kết đúng gói.

### Security test

- [ ] Không response nào chứa API key.
- [ ] Không log nào chứa API key hoặc Authorization header Provider.
- [ ] User không đọc được job của tài khoản khác.
- [ ] Project không thuộc user bị từ chối.
- [ ] Model/provider ngoài gói bị từ chối.
- [ ] Payload quá lớn và request bất thường bị chặn.
- [ ] Desktop cũ không thể lấy key sau cutover.

### End-to-end test

- [ ] Desktop tạo job, chờ và nhận bản dịch thành công.
- [ ] Tắt Desktop giữa chừng, Server vẫn chốt usage.
- [ ] Mở lại Desktop và lấy được kết quả cũ.
- [ ] Provider trả `401`, `403`, `429`, `5xx` và timeout.
- [ ] Server restart khi job đang `QUEUED` hoặc `PROCESSING`.
- [ ] Số token và chi phí xuất hiện đúng trên Admin Revenue.

## 14. Triển khai theo giai đoạn

### Giai đoạn 0 — Baseline và quyết định

- [ ] Chốt các quyết định tại mục 3.
- [ ] Chụp baseline test hiện tại.
- [ ] Lập danh sách Desktop version đang được sử dụng.
- [ ] Kiểm kê key nào từng được cấp qua endpoint cũ.
- [ ] Chốt retention, concurrency và cost ceiling.

Điều kiện hoàn thành: hợp đồng nghiệp vụ được duyệt, chưa thay đổi hành vi production.

### Giai đoạn 1 — Nền tảng Server

- [ ] Tạo schema job và migration idempotent.
- [ ] Tạo API contract không chứa secret.
- [ ] Tạo job service, worker lease và state machine.
- [ ] Tích hợp quota reservation hiện tại.

Điều kiện hoàn thành: job giả lập có thể đi hết trạng thái và khôi phục sau restart.

### Giai đoạn 2 — Provider và settlement

- [ ] Triển khai bốn Provider adapter.
- [ ] Tích hợp credential allocator.
- [ ] Ghi actual usage, ledger và cost.
- [ ] Xử lý retry, cooldown, circuit breaker và unknown.

Điều kiện hoàn thành: Server tự gọi Provider; API key không ra khỏi Server.

### Giai đoạn 3 — Desktop

- [ ] Chuyển Server-managed translation sang API job mới.
- [ ] Thêm polling, resume và cancel.
- [ ] Loại bỏ việc nhận key từ Server.
- [ ] Kiểm thử tương thích project/job cũ.

Điều kiện hoàn thành: Desktop dịch Cloud được mà không có API key của hệ thống.

### Giai đoạn 4 — Admin và quan sát

- [ ] Bổ sung dashboard job/usage/cost/error.
- [ ] Bổ sung cảnh báo capacity key/pool.
- [ ] Bổ sung kill switch và xử lý unknown.
- [ ] Thiết lập log, metric và alert.

Điều kiện hoàn thành: Admin có thể phát hiện và xử lý sự cố mà không truy cập database thủ công.

### Giai đoạn 5 — Cutover

- [ ] Deploy schema và Server mới trước.
- [ ] Bật proxy cho tài khoản nội bộ/canary.
- [ ] Phát hành Desktop mới qua hệ thống updater.
- [ ] Theo dõi lỗi, token và chi phí trong giai đoạn canary.
- [ ] Đặt minimum supported Desktop version.
- [ ] Bắt buộc Desktop cũ cập nhật.
- [ ] Tắt endpoint trả API key.
- [ ] Xoay toàn bộ key từng có khả năng xuất hiện trên Desktop.
- [ ] Xác nhận key cũ đã bị thu hồi tại Provider.

Điều kiện hoàn thành: không còn đường hợp lệ nào để Desktop nhận key của hệ thống.

### Giai đoạn 6 — Hậu kiểm

- [ ] Đối chiếu ledger Server với dashboard/billing Provider.
- [ ] So sánh chi phí thực tế với chi phí snapshot trong hệ thống.
- [ ] Kiểm tra job unknown, retry và chênh lệch token.
- [ ] Kiểm tra hiệu năng, queue latency và tỷ lệ lỗi.
- [ ] Xóa code legacy sau thời gian ổn định đã thống nhất.

## 15. Rollback an toàn

- [ ] Có feature flag dừng nhận job mới nhưng vẫn cho Worker xử lý job đang có.
- [ ] Có khả năng drain queue trước khi deploy lại.
- [ ] Migration database phải tương thích ngược trong giai đoạn chuyển tiếp.
- [ ] Không rollback bằng cách bật lại endpoint trả API key sau khi đã cutover.
- [ ] Nếu proxy gặp sự cố nghiêm trọng, tạm dừng Cloud translation và giữ local processing hoạt động.
- [ ] Giữ bản sao cấu hình và danh sách key trước khi xoay nhưng không lưu secret vào tài liệu/log.

## 16. Tiêu chí nghiệm thu cuối cùng

- [ ] Desktop không nhận, lưu hoặc log API key do hệ thống quản lý.
- [ ] Mọi request Provider đều xuất phát từ hạ tầng Server được kiểm soát.
- [ ] Một `requestId` không tạo nhiều lượt Provider ngoài chủ đích.
- [ ] Token thực tế được ghi bởi Server từ phản hồi Provider.
- [ ] Job vẫn được chốt khi Desktop mất kết nối.
- [ ] Server restart không làm mất job đã nhận.
- [ ] Không thể dùng quá quota thông qua request đồng thời.
- [ ] Usage, subscription snapshot và chi phí liên kết đầy đủ.
- [ ] Admin thấy được capacity, lỗi, unknown và chi phí.
- [ ] Endpoint legacy đã tắt và key cũ đã được xoay.
- [ ] Toàn bộ test unit, integration, security và end-to-end liên quan đều đạt.

## 17. Thứ tự triển khai khuyến nghị

```text
Chốt nghiệp vụ
    -> Schema + API contract
    -> Durable job + quota
    -> Provider adapters
    -> Usage + cost settlement
    -> Desktop integration
    -> Admin/observability
    -> Security/load test
    -> Canary
    -> Force update
    -> Disable legacy
    -> Rotate keys
    -> Hậu kiểm
```

Không triển khai Desktop trước Server và không tắt endpoint cũ trước khi Desktop mới đã được phát hành thành công.
