# BÁO CÁO CHẨN ĐOÁN SỰ CỐ APP BỊ ĐƠ/LAG

## 1. Thông tin báo cáo

| Thuộc tính | Giá trị |
|---|---|
| Dự án | `TOOL_VIETSUB` |
| Thư mục kiểm tra | `D:\laptrinhweb\code_outsrc\TOOL_VIETSUB\TOOL_VIETSUB` |
| Ngày chẩn đoán | 26/08/2026, múi giờ Asia/Bangkok |
| Nhánh Git | `main` |
| Commit baseline | `d9b4642c6ff2f0040bd9bbf0699d5e54dd4bd003` |
| Mức độ sự cố | **P0 / Blocker** — app mở được nhưng các chức năng chính không sử dụng được |
| Trạng thái RCA | Đã xác định và xác nhận nguyên nhân gốc bằng dump + thử nghiệm A/B |
| Trạng thái sửa lỗi | **Đã xử lý bằng cách gỡ hoàn toàn Batch Mode**; đã build, test và smoke test với file tái hiện gốc |

## 2. Tóm tắt điều hành

Nguyên nhân chính của tình trạng app bị đơ không phải là server chưa chạy, không phải database Showcase, và cũng chưa có bằng chứng cho thấy chế độ render software của WebView2 là nguyên nhân trực tiếp.

Nguyên nhân đã được xác nhận là một **deadlock trên UI thread của WinForms trong Batch Mode**. Deadlock phát sinh khi app khởi động với tài khoản đã đăng nhập và có file trạng thái batch tồn đọng chứa một item đang chạy. Frontend tự động gửi message `batch:get`; native host vừa khởi động batch pump, vừa đọc snapshot của hàng đợi. Hai luồng async cùng tranh chấp một `SemaphoreSlim`, trong khi `PublishState()` lại gọi `_stateGate.Wait()` đồng bộ ngay trên UI thread.

Khi semaphore được chuyển cho một continuation đang chờ quay lại chính WinForms UI thread, `PublishState()` chặn UI thread trước khi continuation đó có thể chạy và giải phóng semaphore. Kết quả là UI thread tự chờ một công việc chỉ chính nó mới có thể tiếp tục xử lý.

Hậu quả quan sát được:

- Cửa sổ app vẫn có thể hiển thị nhưng phản hồi rất chậm hoặc đứng hẳn.
- WebView không gửi/nhận được các bridge message một cách bình thường.
- Nút đăng xuất không có tác dụng.
- Tạo dự án không hoàn tất.
- Các chức năng khác phụ thuộc `WebMessageReceived` cũng bị ảnh hưởng.
- Server vẫn có thể hoạt động và xử lý request trong lúc desktop app bị treo.

## 3. Triệu chứng do người dùng báo cáo

Các triệu chứng chính:

1. App mở lên nhưng bị đơ/lag đến mức không sử dụng được.
2. Không đăng xuất được.
3. Không tạo dự án được.
4. Khởi động server cùng app không giải quyết được vấn đề.
5. Sự cố tiếp tục xuất hiện qua nhiều lần mở app.

Nhóm triệu chứng này phù hợp với việc luồng xử lý message của desktop host bị khóa. Đăng xuất và tạo dự án không nhất thiết cùng hỏng ở server; chúng cùng không hoạt động vì message từ React/WebView không còn được UI thread của WinForms xử lý.

## 4. Kiến trúc liên quan đến sự cố

Luồng bình thường của một thao tác trong app:

```mermaid
flowchart LR
    A[React UI trong WebView2] -->|postMessage| B[MainForm.WebMessageReceived]
    B --> C[DesktopWorkspaceCoordinator]
    C --> D[Local services / Batch coordinator]
    C --> E[DesktopApiClient]
    E --> F[ASP.NET Server]
    F --> G[SQL Server]
```

Các message như `auth:logout`, `project:create` và `batch:get` đều đi qua UI thread của `MainForm`. Vì vậy, một deadlock tại `batch:get` có thể làm người dùng hiểu nhầm rằng toàn bộ server, đăng xuất và dự án cùng hỏng.

## 5. Điểm kích hoạt lỗi

Sau khi trạng thái xác thực chuyển sang `authenticated`, React tự động gửi ba message:

```text
project:list
batch:get
ffmpeg:status
```

Vị trí liên quan:

- `TOOL_VIETSUB_APP/ClientApp/src/App.tsx:1546-1549`
- `TOOL_VIETSUB_APP/MainForm.cs:769-770`
- `TOOL_VIETSUB_APP/MainForm.cs:2420-2425`
- `TOOL_VIETSUB_APP/Core/DesktopWorkspaceCoordinator.cs:98-99`
- `TOOL_VIETSUB_APP/Jobs/BatchProcessingCoordinator.cs:120-127`

Điều này có nghĩa người dùng không cần mở màn hình Batch Mode hoặc bấm chạy batch. Chỉ cần đăng nhập thành công là `batch:get` đã có thể kích hoạt đường đi lỗi.

## 6. Trạng thái batch tồn đọng tại thời điểm chẩn đoán

File trạng thái được app đọc:

```text
C:\Users\Admin\AppData\Local\TOOL_VIETSUB\Cache\batch-7d6883cac63f42cc84a2e4aa9dc5839c.json
```

Thông tin quan trọng của trạng thái ban đầu:

| Thuộc tính | Giá trị |
|---|---|
| Kích thước | 810 byte |
| SHA-256 | `93F2819B5142C0A9EAA4558CAEF7255C77EA684DA96CEBAF35DC303CFAA800DD` |
| Số item | 1 |
| Dự án | `teest-2` |
| Operation | `ocr` |
| Trạng thái lưu trong file | `running` |
| Progress | 0% |
| Current operation/job | Chưa có |

Khi `EnsureLoadedAsync()` đọc trạng thái này, code tự động đổi item `running` hoặc `cancelling` về `pending`, xóa thông tin job hiện tại, lưu lại file rồi gọi `EnsurePump()` để tiếp tục xử lý.

Hành vi tự phục hồi này biến batch tồn đọng thành một job có thể được chạy lại ngay trong quá trình UI vừa khởi động. Đây là điều kiện kích hoạt trực tiếp của race/deadlock.

## 7. Phân tích nguyên nhân gốc

### 7.1 Các đoạn code tham gia

`GetStateAsync()` thực hiện ba bước liên tiếp:

```csharp
await EnsureLoadedAsync(ownerUserId, cancellationToken);
EnsurePump();
return await SnapshotAsync(cancellationToken);
```

`PumpAsync()` lấy semaphore, chuyển item từ `pending` sang `running` và giữ semaphore trong lúc ghi file async:

```csharp
await _stateGate.WaitAsync(cancellationToken);
try
{
    // Cập nhật item...
    await SaveStateCoreAsync(state, cancellationToken);
}
finally
{
    _stateGate.Release();
}

PublishState();
```

`SnapshotAsync()` cũng chờ cùng semaphore:

```csharp
await _stateGate.WaitAsync(cancellationToken);
```

Trong khi đó, `PublishState()` sử dụng lệnh chờ đồng bộ:

```csharp
_stateGate.Wait();
snapshot = SnapshotCore();
```

Vị trí chính xác của lệnh gây khóa:

```text
TOOL_VIETSUB_APP/Jobs/BatchProcessingCoordinator.cs:711
```

### 7.2 Chuỗi deadlock chi tiết

```mermaid
sequenceDiagram
    participant UI as WinForms UI thread
    participant GET as GetStateAsync/SnapshotAsync
    participant PUMP as PumpAsync
    participant GATE as SemaphoreSlim
    participant DISK as SaveStateCoreAsync

    UI->>GET: batch:get
    GET->>PUMP: EnsurePump()
    PUMP->>GATE: WaitAsync() thành công
    PUMP->>DISK: Ghi trạng thái async khi vẫn giữ gate
    GET->>GATE: SnapshotAsync.WaitAsync()
    Note over GET,UI: Continuation của SnapshotAsync cần UI context
    DISK-->>PUMP: Ghi file hoàn tất
    PUMP->>GATE: Release()
    Note over GATE,GET: Quyền semaphore được chuyển cho waiter của SnapshotAsync
    PUMP->>GATE: PublishState() gọi Wait() đồng bộ
    Note over UI,GATE: UI thread bị chặn
    Note over GET,UI: SnapshotAsync không thể resume trên UI để Release()
```

Diễn giải theo thứ tự thực tế:

1. `batch:get` được xử lý trên WinForms UI thread.
2. `GetStateAsync()` gọi `EnsureLoadedAsync()` và khôi phục item cũ thành `pending`.
3. `EnsurePump()` gọi `PumpAsync()` ngay trong context của UI thread.
4. Pump lấy `_stateGate`, đổi item thành `running` và bắt đầu `SaveStateCoreAsync()` khi vẫn giữ gate.
5. `GetStateAsync()` tiếp tục gọi `SnapshotAsync()`. Snapshot phải chờ `_stateGate` nên đăng ký một async waiter.
6. Ghi file hoàn tất. Pump giải phóng semaphore. Semaphore chuyển quyền cho waiter của `SnapshotAsync`, nhưng continuation của snapshot đang chờ được chạy trên WinForms UI context.
7. Trước khi UI message loop có cơ hội chạy continuation của snapshot, Pump gọi `PublishState()`.
8. `PublishState()` gọi `_stateGate.Wait()` đồng bộ trên chính UI thread.
9. UI thread đứng chờ semaphore.
10. Continuation đang sở hữu/quyền nhận semaphore lại cần UI thread để chạy và sau đó mới có thể `Release()`.
11. Hai phía chờ lẫn nhau; message loop không thể tiếp tục xử lý thao tác người dùng.

### 7.3 Trạng thái semaphore trong full dump

Trong full dump, đối tượng coordinator và semaphore cho thấy:

- `m_currentCount = 0`
- `m_maxCount = 1`
- `m_waitCount = 1`
- Không có async head/tail còn hiển thị tại đúng thời điểm snapshot

Stack của UI thread lặp lại ở chuỗi:

```text
System.Threading.SemaphoreSlim.Wait()
TOOL_VIETSUB_APP.Jobs.BatchProcessingCoordinator.PublishState() : line 711
TOOL_VIETSUB_APP.Jobs.BatchProcessingCoordinator.PumpAsync() : line 471
TOOL_VIETSUB_APP.Jobs.BatchProcessingCoordinator.SaveStateCoreAsync() continuation
System.Windows.Forms.Control.InvokeMarshaledCallbacks()
WinForms message loop
TOOL_VIETSUB_APP.Program.Main()
```

Ba dump được lấy cách nhau nhiều phút đều bắt lại cùng đường stack này. Đây không phải một stack ngẫu nhiên chỉ xuất hiện một lần.

## 8. Thử nghiệm A/B xác nhận quan hệ nhân quả

Để xác nhận file batch tồn đọng là điều kiện kích hoạt, đã thực hiện thử nghiệm có thể hoàn tác, không sửa code và không xóa dữ liệu.

### Nhánh A — Giữ trạng thái batch gốc

- File batch: 810 byte, có một item `running`.
- App khởi động với tài khoản hiện tại.
- Ba dump liên tiếp bắt UI thread trong `_stateGate.Wait()` tại `PublishState()`.
- Các bridge operation có nguy cơ không được xử lý.

### Nhánh B — Tạm di chuyển file batch gốc và để app tạo state rỗng

- File state mới: 165 byte.
- SHA-256 state rỗng: `9D7630DA460416A26B2BB93DEBF47FB793ED276B5E6F083CD587FCD75CA0F64C`.
- App khởi động và nhận `batch:get` nhưng không có item pending để chạy.
- Dump đối chứng cho thấy UI thread ở trạng thái bình thường:

```text
Windows.Win32.PInvoke.WaitMessage()
System.Windows.Forms.Application...RunMessageLoop()
TOOL_VIETSUB_APP.Program.Main()
```

### Hoàn nguyên sau A/B

- Process app thử nghiệm đã được dừng trước khi thay đổi file.
- File state rỗng được giữ lại làm bằng chứng.
- File batch gốc được đưa về đúng đường dẫn ban đầu.
- Hash sau khôi phục trùng hoàn toàn với hash trước thử nghiệm:

```text
93F2819B5142C0A9EAA4558CAEF7255C77EA684DA96CEBAF35DC303CFAA800DD
```

Kết quả A/B chứng minh rằng trạng thái batch tồn đọng kết hợp với cơ chế khóa trong `BatchProcessingCoordinator` là nguyên nhân kích hoạt tình trạng UI bị khóa.

## 9. Vì sao đăng xuất và tạo dự án không hoạt động

### 9.1 Nguyên nhân trực tiếp

Các message sau đều được dispatch trong `MainForm` trên UI thread:

- `auth:logout`
- `project:create`
- `batch:get`

Khi `batch:get` đã khóa UI thread, app không thể tiếp tục dispatch `auth:logout` hoặc `project:create`. Vì vậy, hai chức năng này thất bại như một hậu quả của deadlock chung, không phải bằng chứng rằng hai API riêng biệt cùng bị lỗi.

### 9.2 Điểm yếu phụ của luồng đăng xuất

Luồng logout hiện tại thực hiện tuần tự:

1. Đưa UI auth sang trạng thái busy.
2. Chờ đóng workspace hiện tại.
3. Chờ `_authSessionManager.LogoutAsync()`.
4. Sau đó mới post trạng thái signed-out về React.

Vị trí: `TOOL_VIETSUB_APP/MainForm.cs:873-877`.

Ngay cả sau khi sửa deadlock batch, luồng này vẫn nên có timeout/cancellation/recovery rõ ràng. Nếu đóng workspace hoặc API logout chậm, người dùng có thể tiếp tục thấy cảm giác "bấm không có tác dụng".

### 9.3 Điểm yếu phụ của luồng tạo dự án

`DesktopWorkspaceCoordinator.CreateAsync()` gọi API tạo project trên server trước, sau đó mới đóng project hiện tại và tạo manifest local.

Vị trí:

- `TOOL_VIETSUB_APP/MainForm.cs:1272-1290`
- `TOOL_VIETSUB_APP/Core/DesktopWorkspaceCoordinator.cs:123-142`

React có watchdog 45 giây tại:

```text
TOOL_VIETSUB_APP/ClientApp/src/lib/projectOperation.ts:1
```

Đây không phải nguyên nhân gốc của tình trạng treo hiện tại, nhưng là rủi ro UX cần kiểm tra sau khi UI deadlock được sửa.

## 10. Kết quả kiểm tra server, API và database

### 10.1 Server vẫn hoạt động khi app treo

Timeline từ log/event hệ thống:

| Thời điểm | Sự kiện |
|---|---|
| 17:37:27 | Server hiện hữu xử lý request landing |
| 17:37:29 | Một lần chạy server thứ hai báo không bind được cổng `7198` vì cổng đã được server hiện hữu sử dụng |
| 17:37:58 | Windows ghi nhận desktop app `AppHangB1` |
| 17:38:10 | Server hiện hữu tiếp tục xử lý request |

Do server vẫn xử lý request sau thời điểm app bị ghi nhận treo, kết luận "app lỗi vì server chưa chạy" không phù hợp với bằng chứng.

Trong lần kiểm tra có kiểm soát, server lắng nghe:

- HTTPS: `https://localhost:7198`
- HTTP: `http://localhost:5177`

Auth refresh và các truy vấn account đã đi qua server thành công trong các lần app thử nghiệm khởi động.

### 10.2 Vai trò của `TOOL_VIETSUB_SHOWCASE_V10.sql`

Database/script Showcase phục vụ nghiệp vụ nội dung trình diễn/landing page công khai. Vấn đề bảng Showcase có thể làm route `/` hoặc phần showcase lỗi, nhưng không nằm trên đường xử lý desktop bridge của:

- `batch:get`
- `auth:logout`
- `project:create`

Vì vậy, lỗi Showcase là vấn đề độc lập và không giải thích được UI thread bị chặn trong `SemaphoreSlim.Wait()`.

### 10.3 Side effect bình thường khi chạy server kiểm tra

Không chạy SQL thủ công. Tuy nhiên, server khi khởi động có các hosted service thực hiện nghiệp vụ bình thường như:

- Cleanup reservation/challenge hết hạn.
- Reconcile trạng thái cloud.
- Refresh/rotate auth session khi app thử nghiệm xác thực lại.

Đây là hành vi runtime hiện có của hệ thống, không phải thay đổi schema hoặc can thiệp dữ liệu bằng script chẩn đoán.

## 11. Kiểm tra WebView2 và chế độ render

### 11.1 A/B software và hardware

Hai lần chạy idle có kiểm soát cho kết quả:

| Chế độ | Thời lượng | Mẫu responding | CPU host tăng | RAM host tối đa | CPU WebView tăng | RAM WebView tối đa |
|---|---:|---:|---:|---:|---:|---:|
| Software | 38 giây | 18/18 | 0,016 giây | 81,2 MB | 0,188 giây | 397 MB |
| Hardware | 39 giây | 18/18 | 0 giây | 81,7 MB | 0,203 giây | 409 MB |

Số liệu idle không cho thấy software composition là nguồn gây CPU cao hoặc nguyên nhân trực tiếp của lần treo hiện tại.

### 11.2 Lỗi WebView2 riêng biệt

Windows Event Log có một crash trước đó lúc khoảng 14:32 tại:

```text
EmbeddedBrowserWebView.dll
Version 151
Exception 0x80000003
```

Đây là một sự cố thật cần hardening riêng, nhưng khác với `AppHangB1` lúc 17:37 và khác với deadlock batch đã được bắt trong managed dump. Không nên gộp hai lỗi thành một nguyên nhân duy nhất.

## 12. Đối chiếu Git và phạm vi regression

Tại baseline kiểm tra, working tree đã có khoảng 369 mục modified/untracked từ trước. Những thay đổi này được bảo toàn.

Đối chiếu với `HEAD` cho thấy:

- `HEAD` chưa có bridge message `batch:*` trong `MainForm`.
- `HEAD` chưa có Batch Mode trong `DesktopWorkspaceCoordinator`.
- `TOOL_VIETSUB_APP/Jobs/BatchProcessingCoordinator.cs` hiện là file untracked.
- `TOOL_VIETSUB_APP.Tests/BatchProcessingCoordinatorTests.cs` hiện là file untracked.

Do đó, regression được đưa vào trong nhóm thay đổi Batch Mode đang tồn tại ở working tree, chưa nằm trong commit baseline.

Ngoài file báo cáo Markdown này, quá trình lập báo cáo không chỉnh sửa source code hoặc SQL.

## 13. Vì sao test hiện tại không bắt được lỗi

Test batch hiện tại:

```text
BatchProcessingCoordinatorTests.Enqueue_BothOperations_RunsSequentiallyAndPersistsCompletion
```

đã pass. Tuy nhiên, test này chạy trong môi trường test async/thread pool thông thường, không mô phỏng WinForms single-thread `SynchronizationContext`.

Trong thread pool:

- Một continuation đang chờ semaphore có thể chạy trên worker thread khác.
- Worker thread đó có thể giải phóng semaphore.
- `_stateGate.Wait()` cuối cùng có thể tiếp tục thay vì khóa vĩnh viễn.

Trong WinForms:

- Continuation có thể bị marshal về đúng UI thread.
- UI thread lại đang bị `_stateGate.Wait()` chặn.
- Không có thread UI thứ hai để chạy continuation.

Đây là lý do test logic tuần tự vẫn xanh nhưng app thực tế bị treo.

Các kiểm tra đã chạy trong quá trình chẩn đoán:

- React/UI: 54 test pass.
- Nhóm desktop test mục tiêu: 21 test pass.
- Riêng `BatchProcessingCoordinatorTests`: 1 test pass.

Kết quả pass không phủ định deadlock; nó chỉ cho thấy coverage hiện tại thiếu mô phỏng UI synchronization và cạnh tranh semaphore lúc startup.

## 14. Phạm vi ảnh hưởng

### 14.1 Nhóm có nguy cơ cao

- Tài khoản có file `batch-<user-id>.json` tồn đọng.
- File chứa item `running`, `cancelling` hoặc `pending`.
- App được mở lại sau khi batch trước đó bị gián đoạn.
- Frontend tự động gửi `batch:get` ngay sau khi xác thực.

### 14.2 Nhóm có nguy cơ thấp hơn

- Tài khoản chưa từng sử dụng Batch Mode.
- File batch rỗng hoặc không có item cần pump.
- Batch đã hoàn tất và không được tự động khởi động lại.

### 14.3 Chức năng bị ảnh hưởng gián tiếp

Khi UI thread bị khóa, gần như mọi chức năng bridge có thể bị ảnh hưởng, gồm:

- Đăng xuất/refresh tài khoản.
- Danh sách, tạo, mở, đổi tên dự án.
- Điều khiển batch.
- Kiểm tra/cài FFmpeg.
- Chạy OCR/transcription/export.
- Nhận cập nhật progress/state từ native host.

## 15. Workaround vận hành tạm thời

Workaround chỉ nên sử dụng để khôi phục khả năng mở app trước khi có bản sửa code:

1. Đóng hoàn toàn `TOOL_VIETSUB_APP.exe`.
2. Sao lưu file `batch-<user-id>.json` sang một vị trí an toàn.
3. Di chuyển file khỏi thư mục `AppData\Local\TOOL_VIETSUB\Cache`; không xóa ngay.
4. Mở lại app. App sẽ tạo một trạng thái batch rỗng.
5. Không khôi phục trực tiếp file batch cũ khi vẫn dùng bản code lỗi, vì việc đó có thể tái kích hoạt deadlock.

Tác động của workaround:

- App có thể sử dụng lại nếu không còn điều kiện kích hoạt batch pump.
- Danh sách batch cũ tạm thời không xuất hiện trong app.
- Dữ liệu batch cũ vẫn có thể phục hồi từ bản sao sau khi code đã được sửa hoặc sau khi có migration an toàn.

Trong phiên chẩn đoán, workaround chỉ được thực hiện tạm thời để A/B rồi đã hoàn nguyên. Trạng thái người dùng hiện vẫn là trạng thái gốc, vì vậy app vẫn có thể tái hiện lỗi.

## 16. Phương án sửa code đề xuất

### 16.1 Sửa bắt buộc

1. **Loại bỏ mọi lệnh chờ đồng bộ trên `_stateGate`**
   
   `PublishState()` không được gọi `_stateGate.Wait()` trên UI thread. Nên chuyển thành async hoặc truyền vào một snapshot đã được tạo an toàn.

2. **Không giữ `_stateGate` xuyên qua file I/O async nếu có thể**
   
   Cập nhật state và tạo snapshot dưới gate; sau đó giải phóng gate trước khi serialize/flush. Nếu cần bảo đảm thứ tự ghi, sử dụng một persistence queue/lock riêng.

3. **Tách thao tác đọc trạng thái khỏi thao tác khởi động pump**
   
   `GetStateAsync()` hiện vừa đọc state vừa gọi `EnsurePump()`. Getter có side effect lớn, khiến một message chỉ yêu cầu state có thể khởi động job ngay trong UI startup. Nên có bước initialize/recover/resume rõ ràng.

4. **Không để coordinator nội bộ phụ thuộc ngầm vào WinForms UI context**
   
   Audit các `await` trong coordinator và persistence. Các continuation không cần UI nên chạy ngoài UI context; event gửi về UI phải dùng cơ chế marshal rõ ràng như `PostFromAnyThread` hiện có.

5. **Xác định chính sách phục hồi batch bị gián đoạn**
   
   Không nên mặc định biến `running` thành `pending` rồi chạy ngay khi UI chưa sẵn sàng. Có thể chuyển thành `interrupted`/`paused` và yêu cầu người dùng bấm tiếp tục.

### 16.2 Hardening nên làm cùng đợt

- Thêm timeout/cancellation cho logout và project operation.
- Đảm bảo logout local vẫn hoàn tất hoặc có thông báo rõ nếu remote logout lỗi.
- Không để một bridge handler dài chặn toàn bộ message dispatch.
- Bổ sung log correlation ID cho từng WebView message.
- Log thời gian chờ/lấy/release semaphore ở mức debug.
- Thêm WebView2 process-failed recovery cho lỗi browser process riêng biệt.

## 17. Kế hoạch kiểm thử regression

### 17.1 Unit test bắt buộc

1. Tạo một `SynchronizationContext` single-thread tương đương UI.
2. Persist file batch có một item `running`.
3. Gọi `GetStateAsync()` trên UI context.
4. Cho phép `SaveStateCoreAsync()` yield thật sự.
5. Xác nhận task hoàn tất trong timeout ngắn và UI context vẫn xử lý callback.
6. Test phải fail với code hiện tại và pass sau bản sửa.

### 17.2 Concurrency test

- Nhiều `GetStateAsync()` đồng thời khi pump đang ghi file.
- `batch:get` lặp lại liên tục trong lúc item đổi trạng thái.
- `StateChanged` được publish trong lúc snapshot khác đang chờ.
- Enqueue/pause/cancel/retry/clear cùng tranh chấp state gate.
- Dispose/cancel trong lúc file I/O đang chạy.

### 17.3 Recovery test

- Startup với item `running`.
- Startup với item `cancelling`.
- Startup với item `pending`.
- File JSON hỏng hoặc `.tmp` tồn đọng.
- App bị kill trong lúc save và mở lại.
- Người dùng có nhiều tài khoản với các file batch khác nhau.

### 17.4 Integration/UI test

Sau khi app mở với batch tồn đọng, phải xác nhận:

- Cửa sổ vẫn repaint và kéo/resize được.
- Đăng xuất hoàn tất.
- Tạo dự án hoàn tất.
- Mở Batch dialog lấy được state.
- Pause/cancel/retry hoạt động.
- Project list và FFmpeg status vẫn trả về.
- Server chậm hoặc tạm mất kết nối không khóa UI thread.

### 17.5 Soak test

- Chạy app tối thiểu 30–60 phút với batch nhiều item.
- Lặp lại đóng/mở app giữa các trạng thái job.
- Theo dõi UI latency, CPU, RAM, số thread và thời gian giữ semaphore.

## 18. Tiêu chí nghiệm thu bản sửa

Bản sửa chỉ được coi là hoàn thành khi đạt đầy đủ:

1. Không còn `_stateGate.Wait()` hoặc sync-over-async tương đương trên UI path.
2. Regression test với single-thread synchronization context pass ổn định.
3. Startup bằng chính file batch 810 byte trước đây không làm UI đứng.
4. Dump khi idle cho thấy UI thread ở message loop hoặc xử lý message, không chờ semaphore batch.
5. Đăng xuất và tạo dự án hoạt động khi batch tồn đọng.
6. Batch vẫn persist đúng và chạy tuần tự theo nghiệp vụ.
7. Không mất dữ liệu batch khi app bị dừng giữa chừng.
8. Toàn bộ test UI/desktop hiện có vẫn pass.
9. Không phát sinh regression cho auth, project, quota, OCR và transcription.

## 19. Danh sách bằng chứng chẩn đoán

Thư mục bằng chứng:

```text
D:\TVS_DIAG_b83f7a21
```

| File | Kích thước | SHA-256 | Ý nghĩa |
|---|---:|---|---|
| `healthy-software-10068.dmp` | 4.385.401 byte | `336BFC0BFF18AF31BFE9943D573365CFEDA8D6F6E0405802BC376328099AA880` | Mini dump trạng thái có batch gốc; bắt UI trong `PublishState()` |
| `healthy-software-full-10068.dmp` | 247.713.601 byte | `73B4DD6CD146F3C421BC09AB5862B629A613986245AC3DB6C1DE86405C1FBB92` | Full dump dùng xác định semaphore, waiter và message `batch:get` |
| `probe3-10068.dmp` | 4.315.528 byte | `724BB4DC55CE8BF1C9809B040C73860E6C3B4C1A163902AE8674D41A99A522FB` | Dump thứ ba xác nhận stack lặp lại |
| `no-batch-1432.dmp` | 4.320.172 byte | `84E2109E9EF1B3BBB27448A41361A1D1C4A728DD0516E479F0BC64CEF519DFD2` | Dump A/B với batch rỗng; UI ở `WaitMessage()` bình thường |
| `generated-empty-batch-7d6883cac63f42cc84a2e4aa9dc5839c.json` | 165 byte | `9D7630DA460416A26B2BB93DEBF47FB793ED276B5E6F083CD587FCD75CA0F64C` | State rỗng được app tạo trong nhánh đối chứng |

Log server chẩn đoán:

```text
%TEMP%\TVS_DIAG_b83f7a21\server.stdout.log
%TEMP%\TVS_DIAG_b83f7a21\server.stderr.log
```

Lưu ý bảo mật: full memory dump có thể chứa đường dẫn local, dữ liệu runtime hoặc token xác thực trong bộ nhớ. Không đưa các dump này lên Git hoặc chia sẻ công khai. Chỉ xóa sau khi bản sửa đã được xác nhận và có phê duyệt dọn bằng chứng.

## 20. Môi trường tại thời điểm kiểm tra

| Thành phần | Giá trị |
|---|---|
| .NET SDK | 10.0.301 |
| .NET Runtime | 10.0.9 |
| WebView2 Runtime | 151.0.4129.107 |
| WebView2 SDK package | 1.0.4129.50 |
| API base URL mặc định | `https://localhost:7198/` |
| WebView composition mặc định | `software` với `--disable-gpu-compositing` |

Baseline binary trước khi chạy test build:

| File | SHA-256 |
|---|---|
| `TOOL_VIETSUB_APP.exe` | `8D95ECEE0000990A9BA06F49C343FCF84E999D1FFCB8A6A3F8F81A64715551BC` |
| `TOOL_VIETSUB_APP.dll` | `07038EA0A493381E1ED0E511E571CC40A1039B006BD35017BEF0E7B5E6CA7ED3` |
| `TOOL_VIETSUB_SERVER.dll` | `094301615289955B865E7312552850BFE140B7D97DADFEA84EC207655DB7B535` |

## 21. Trạng thái sau phiên chẩn đoán

- Không còn process `TOOL_VIETSUB_APP.exe` do phiên chẩn đoán khởi chạy.
- Server PID `32964` và launcher `dotnet` PID `2816` do phiên chẩn đoán khởi chạy đã được dừng.
- Không dừng hoặc kill một server ngoài phạm vi phiên kiểm tra.
- File batch người dùng đã được khôi phục đúng hash.
- Không chạy SQL thủ công.
- Không sửa source code để khắc phục lỗi.
- Task sửa code vẫn ở trạng thái chờ phê duyệt.

## 22. Kết luận cuối cùng

Sự cố app hiện tại là một deadlock có thể tái hiện trong Batch Mode:

```text
Batch state tồn đọng
  -> React tự gửi batch:get
  -> GetStateAsync khởi động PumpAsync và SnapshotAsync
  -> hai continuation tranh chấp SemaphoreSlim trên UI context
  -> PublishState gọi Wait() đồng bộ
  -> WinForms UI thread bị khóa
  -> logout, tạo dự án và các bridge message khác không hoạt động
```

Mức độ tin cậy của kết luận: **rất cao**, dựa trên ba dump cùng stack, full-dump object state, timeline server vẫn sống, và A/B bằng chính file batch của người dùng.

Tại thời điểm chẩn đoán, ưu tiên đề xuất là sửa cơ chế đồng bộ trong `BatchProcessingCoordinator`. Sau đó phương án triển khai được duyệt là gỡ hoàn toàn Batch Mode vì tính năng này nằm ngoài phạm vi V1/MVP và chưa có trong commit baseline. Kết quả triển khai được ghi tại mục 23. Các vấn đề WebView2 crash, logout timeout và project watchdog vẫn là các hạng mục hardening riêng.

## 23. Kết quả triển khai gỡ Batch Mode

Ngày 26/08/2026, Batch Mode đã được gỡ khỏi ứng dụng desktop chính và cây mã `SubVid.App` tương ứng:

- Gỡ UI, dialog, state, type, CSS và toàn bộ message `batch:*` khỏi React.
- Gỡ bridge handler và event batch khỏi `MainForm`.
- Gỡ `BatchProcessingCoordinator`, các API batch và các wrapper OCR/STT dành riêng cho batch.
- Giữ nguyên OCR, transcription, quota và cơ chế recovery job chạy đơn lẻ.
- Gỡ test chỉ dành cho coordinator đã bị loại bỏ.
- Không xóa hoặc chỉnh sửa file `batch-<user-id>.json` của người dùng.
- Không thay đổi Server, SQL hoặc Showcase để xử lý lỗi này.

Kiểm tra tĩnh sau thay đổi không còn các contract/type đặc thù gồm `batch:*`, `BatchProcessingCoordinator`, `BatchQueue*`, `BatchOperations`, `BatchItemStatuses` và `batchItemId` trong source/test của hai app. Những vị trí sử dụng từ “batch” cho chia lô dịch, OCR hoặc checkpoint nội bộ không thuộc tính năng Batch Mode và được giữ nguyên.

Kết quả kiểm thử:

| Phạm vi | Kết quả |
|---|---|
| React `TOOL_VIETSUB_APP` | 54/54 test pass; TypeScript/Vite build pass |
| Solution `TOOL_VIETSUB.slnx` | Release build pass, 0 warning, 0 error |
| .NET `TOOL_VIETSUB_APP.Tests` | 367 pass, 15 skip do yêu cầu SQL, 0 fail |
| React `SubVid.App` | 51/51 test pass; TypeScript/Vite build pass |
| `SubVid.App` | Release build pass, 0 warning, 0 error |
| .NET `SubVid.App.Tests` | 359 pass, 0 skip, 0 fail |

Smoke test đã khởi chạy đúng binary Release mới trong 12 giây với file batch 810 byte gốc vẫn nằm tại vị trí cũ. Process báo `Responding=True`, sử dụng khoảng 69,8 MB working set và đóng graceful. File batch giữ nguyên:

```text
SHA-256 trước = 93F2819B5142C0A9EAA4558CAEF7255C77EA684DA96CEBAF35DC303CFAA800DD
SHA-256 sau   = 93F2819B5142C0A9EAA4558CAEF7255C77EA684DA96CEBAF35DC303CFAA800DD
LastWriteTime trước/sau = 2026-08-26T11:22:33.4665211Z
```

Kết quả này xác nhận binary mới không còn đọc, ghi hoặc tự phục hồi queue batch khi khởi động, nên đường kích hoạt deadlock P0 đã được loại bỏ. Smoke test chạy ẩn không thao tác trực tiếp các nút logout/tạo dự án; hai luồng này được bảo toàn về source và toàn bộ test hiện có vẫn pass.
