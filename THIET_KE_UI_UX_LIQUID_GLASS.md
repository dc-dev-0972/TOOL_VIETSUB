# Thiết kế thanh điều hướng Liquid Glass cho TOOL_VIETSUB

**Đề xuất chọn [GlassKit](https://github.com/JUNGHERZ/GlassKit)** để tạo thanh điều hướng dọc nổi giống ảnh tham khảo. Dùng CSS để tạo nền kính mờ và viền phản sáng. Dùng mô-đun Droplet để vòng chọn trượt giữa các biểu tượng khi người dùng bấm hoặc kéo.

**Trạng thái** — Đã kiểm tra mã nguồn và chạy bản thử riêng trên Edge. Chưa tích hợp vào TOOL_VIETSUB hoặc cài thêm thư viện cho ứng dụng.

## 1. Các dự án mã nguồn mở đã kiểm tra

| Dự án | Điểm đáng tham khảo | Demo hoặc mã nguồn | Giấy phép |
| --- | --- | --- | --- |
| [JUNGHERZ/GlassKit](https://github.com/JUNGHERZ/GlassKit) | Thanh dọc nổi, chế độ chỉ hiện biểu tượng, vòng chọn có thể kéo và trượt như giọt nước. Sát ảnh tham khảo nhất. | [Thanh dọc](https://glasskit.jungherz.com/docs.html#tab-bar-floating-vertical) · [Hiệu ứng Droplet](https://glasskit.jungherz.com/docs.html#droplet) | [MIT](https://github.com/JUNGHERZ/GlassKit/blob/main/LICENSE) |
| [hamidrezazargham/liquidkit](https://github.com/hamidrezazargham/liquidkit) | Thành phần React `Dock` hỗ trợ bố cục dọc, nút tròn 46 px ở cỡ vừa và trạng thái đang chọn. Có hiệu ứng khúc xạ ở mép kính. | [Demo](https://hamidrezazargham.github.io/liquidkit/) · [Dock.tsx](https://github.com/hamidrezazargham/liquidkit/blob/main/src/components/Dock/Dock.tsx) | [MIT](https://github.com/hamidrezazargham/liquidkit/blob/main/LICENSE) |
| [rdev/liquid-glass-react](https://github.com/rdev/liquid-glass-react) | Tạo hiệu ứng khúc xạ và biến dạng theo con trỏ. Có thể tham khảo nếu muốn làm nổi bật một nút hoặc vùng kính nhỏ. | [Demo](https://liquid-glass.maxrovensky.com/) · [Mã React](https://github.com/rdev/liquid-glass-react/blob/master/src/index.tsx) | [MIT](https://github.com/rdev/liquid-glass-react/blob/master/LICENSE) |
| [mawtechsolutions/react-glass-ui](https://github.com/mawtechsolutions/react-glass-ui) | Thành phần `GlassSidebar` hỗ trợ thu gọn, mở rộng, hiển thị nhãn và điều chỉnh chiều rộng. | [GlassSidebar.tsx](https://github.com/mawtechsolutions/react-glass-ui/blob/main/src/components/GlassSidebar/GlassSidebar.tsx) | [MIT](https://github.com/mawtechsolutions/react-glass-ui/blob/main/LICENSE) |

Khi đưa mã nguồn vào bản phân phối, giữ thông báo bản quyền và nội dung giấy phép MIT tương ứng. Dự án đã có [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) để ghi nhận các thành phần bên thứ ba.

## 2. Thông số thiết kế

Phong cách kết hợp **Glassmorphism** cho lớp kính mờ và **Liquid Glass** cho vòng chọn chuyển động. Các giá trị bên dưới lấy từ bản thử, có thể điều chỉnh sau khi xem trên nền thật của trình biên tập.

| Thành phần | Giá trị trong bản thử |
| --- | --- |
| Thanh thu gọn | Rộng 72 px, bán kính góc 36 px, chỉ hiện biểu tượng |
| Thanh mở rộng | Rộng 218 px, bán kính góc 27 px, hiện thêm tên chức năng |
| Nút điều hướng | 46 × 46 px khi thu gọn, biểu tượng 20 px, khoảng cách dọc 6 px |
| Nền kính | Tông xanh xám trong suốt, làm mờ 12 px, độ bão hòa 132% |
| Viền và bóng | Viền sáng 1 px, bóng nhẹ bên ngoài và phản sáng ở mép trong |
| Mục đang chọn | Vòng tròn trắng trong suốt khi thu gọn, chuyển thành hình viên thuốc khi mở rộng |
| Chuyển động | Mép trước di chuyển trong 245 ms, mép sau theo trong 360 ms để tạo cảm giác giọt nước |
| Điểm nhấn | Xanh ngọc `#81F8FF` cho chấm thông báo và biểu tượng hiệu ứng |

## 3. Cách sử dụng

- **Mở rộng hoặc thu gọn** bằng nút mũi tên tròn ở mép trên bên phải của thanh.
- **Chuyển mục** bằng cách bấm biểu tượng hoặc kéo vòng chọn đến mục mong muốn. Giữ bốn mục hiện có của ứng dụng là Trang chủ, Biên tập, Kho giọng và Tài khoản.
- **Tìm mục** bằng biểu tượng kính lúp. Bản thử hỗ trợ gõ tiếng Việt không dấu, nhấn `Enter` để chọn và `Esc` để đóng.
- **So sánh hai hiệu ứng** bằng nút giọt nước. Khi tắt chuyển động, mục đang chọn vẫn có nền và viền để dễ nhận biết.
- **Kiểm tra độ tương phản** bằng nút mặt trời hoặc mặt trăng. Nút này thay đổi độ sáng ảnh nền trong bản thử. Khi tích hợp, nên dùng chế độ sáng và tối có sẵn của ứng dụng.

## 4. Hướng tích hợp vào TOOL_VIETSUB

Giao diện hiện dùng React, TypeScript, Tailwind CSS và Lucide trong WebView2 của ứng dụng WinForms. Có thể giữ các biểu tượng và logic điều hướng hiện có, chỉ bổ sung lớp kính cùng hiệu ứng cho mục đang chọn.

1. Tái sử dụng danh sách `navItems`, trạng thái `activeNav` và hàm `onNavChange` trong [Header.tsx](TOOL_VIETSUB_APP/ClientApp/src/components/Header.tsx). Giữ các nút điều khiển cửa sổ trên thanh tiêu đề.
2. Tách kiểu dáng của thanh điều hướng vào CSS riêng. Dùng màu từ [tokens.css](TOOL_VIETSUB_APP/ClientApp/src/styles/tokens.css) để đồng bộ với hai giao diện sáng và tối.
3. Gắn [mô-đun Droplet của GlassKit](https://github.com/JUNGHERZ/GlassKit/blob/bad6c458ac80516eb33eab69f3c2ba0aec3776b9/glasskit-droplet.js) vào thanh dọc bằng `attachDroplet()`. Cập nhật lớp `is-active` theo React và gọi `destroy()` khi gỡ thành phần.
4. Chỉ áp dụng hiệu ứng kính cho thanh điều hướng và vòng chọn. Giữ màu vùng xem video, phụ đề và timeline ổn định để người dùng dễ kiểm tra nội dung.
5. Giữ tên truy cập cho từng nút, hiển thị chú thích khi rê chuột hoặc dùng bàn phím và hỗ trợ `prefers-reduced-motion`.

## 5. Bản thử và phạm vi kiểm chứng

Bản thử dùng mô-đun chuyển động của GlassKit 1.52.1 với CSS tùy chỉnh và [ảnh nền của Alexandre Chambon trên Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Mountain_lake_in_Grand_Teton_National_Park_(Unsplash).jpg). Hiệu ứng bóng nước được tạo bằng viền, ánh sáng và chuyển động của vòng chọn.

Bản thử trong cuộc trò chuyện được lưu cục bộ tại `.codex-build/ui-glass/thanh-dieu-huong.html`. Đây là một đoạn HTML dùng trình hiển thị của cuộc trò chuyện. Thư mục `.codex-build` được Git bỏ qua nên tệp này không đi kèm khi sao chép kho mã.

### Đã kiểm tra trên Edge

- [x] Thu gọn, mở rộng, chuyển mục bằng chuột, kéo vòng chọn và chọn bằng bàn phím.
- [x] Tìm kiếm không dấu, hiển thị trạng thái không có kết quả và đóng tìm kiếm bằng `Esc`.
- [x] Bật hoặc tắt bóng nước, đổi độ sáng nền và kiểm tra chế độ giảm chuyển động.
- [x] Hiển thị ở chiều rộng 320 px và 708 px với tùy chọn `--disable-gpu-compositing` tương ứng với cấu hình mặc định trong [WebViewRenderingPolicy.cs](TOOL_VIETSUB_APP/Core/WebViewRenderingPolicy.cs).

### Cần kiểm tra trong ứng dụng thực tế

- [ ] So sánh mức dùng CPU, GPU và độ mượt khi bật hoặc tắt hiệu ứng trong lúc phát video và kéo timeline.
- [ ] Kiểm tra khả năng đọc biểu tượng, nhãn và vòng chọn trên nền sáng, tối và nền ít chi tiết.
- [ ] Kiểm tra thanh mở rộng ở các mức thu phóng Windows, tránh che phụ đề hoặc thu hẹp vùng xem video quá mức.
- [ ] Nếu hiệu ứng làm giảm độ mượt, thử giảm bán kính làm mờ hoặc chuyển sang nền kính tĩnh rồi đo lại.
