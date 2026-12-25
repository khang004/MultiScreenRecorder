<div align="center">

<img src="https://raw.githubusercontent.com/khang004/MultiScreenRecorder/main/logo.svg" alt="Multi Screen Recorder" width="96" height="96" />

# Multi Screen Recorder

**Ứng dụng quay độc lập nhiều màn hình, tách riêng âm thanh ứng dụng & thu âm Micro cho Windows 10/11**

[![Version](https://img.shields.io/badge/Phiên%20bản-v1.2.1-d63a4c?style=for-the-badge)](https://github.com/khang004/MultiScreenRecorder/releases/latest)
[![Platform](https://img.shields.io/badge/Nền%20tảng-Windows%2010%20%2F%2011%20(64--bit)-0078D6?style=for-the-badge&logo=windows)](https://github.com/khang004/MultiScreenRecorder/releases/latest)
[![No Admin](https://img.shields.io/badge/Cài%20đặt-Không%20cần%20Admin-22a06b?style=for-the-badge)](https://khang004.github.io/MultiScreenRecorder/)

[**⬇ Tải bản cài đặt (.exe)**](https://github.com/khang004/MultiScreenRecorder/releases/download/v1.2.1/MultiScreenRecorder-Setup-v1.2.1.exe) &nbsp;·&nbsp;
[**🌐 Trang tải web**](https://khang004.github.io/MultiScreenRecorder/) &nbsp;·&nbsp;
[**📦 Tất cả phiên bản**](https://github.com/khang004/MultiScreenRecorder/releases)

</div>

---

## ✨ Tính năng nổi bật

| Tính năng | Mô tả chi tiết |
| :--- | :--- |
| 🖥️ **Quay độc lập nhiều màn hình** | Hỗ trợ đồng thời tối đa **3 màn hình** (1080p, 2K 1440p, đa DPI `PerMonitorV2`). Tự động nhận diện khi cắm/rút màn hình và đọc tần số quét (Hz). |
| 🎧 **Tách tiếng riêng từng ứng dụng** | Dùng **WASAPI Process Loopback** (Windows 10/11) để thu riêng tiếng cho từng màn hình — lý tưởng khi chạy song song **BlueStacks & LDPlayer** hoặc **Chrome & Edge** mà không bị lẫn tiếng. |
| 🎙️ **Thu âm Micro riêng từng màn hình** | Bật/tắt Micro độc lập trên từng thẻ màn hình, hỗ trợ **chọn Micro rời (USB, tai nghe Bluetooth...)** trong **⚙ Cài đặt → 🎙 Micro**, tự tăng âm lượng (+8 dB) kèm limiter chống vỡ tiếng và trộn chung 1 track AAC. |
| 🚀 **Mượt mà & không nhấp nháy chuột** | Ưu tiên **DXGI Desktop Duplication (`ddagrab`)** kết hợp mã hóa GPU **NVIDIA NVENC** (tự động chuyển sang `libx264` / `gdigrab` nếu máy không hỗ trợ), hỗ trợ **30 / 60 / 90 / 120 FPS** hoặc tự động theo màn hình. |
| 👻 **Tàng hình cửa sổ app khi quay** | Tự động bật `WDA_EXCLUDEFROMCAPTURE` khi quay — mắt bạn vẫn nhìn thấy và thao tác bình thường, nhưng **cửa sổ app hoàn toàn biến mất trong video** (tắt luôn thanh Snap Layouts trắng của Windows 11 khi kéo cửa sổ). |
| 🛡️ **Chống mất video khi crash / mất điện** | Ghi tạm ra `.mkv` rồi tự động remux sang `.mp4` (`+faststart`), tự động bù độ lệch tiếng–hình và cập nhật header âm thanh định kỳ. |
| 👁️ **Xem trước trực tiếp & Giao diện gọn** | Live preview mượt **20 FPS** (`WriteableBitmap` không rò rỉ RAM, tự giãn to sắc nét `640px` khi phóng to cửa sổ, tự hạ 2 FPS khi đang quay). Giao diện **Sáng / Tối / Theo hệ thống**, tối ưu cho màn hình nhỏ & DPI cao. |
| 🔔 **Thông báo & Tự cập nhật 1 chạm** | Nút **🔔 Thông báo** nhận tin mới trực tuyến, popup thông báo phiên bản mới rõ ràng, cửa sổ thanh tiến trình tải kèm xác thực **SHA-256**, tự mở tab **🔄 Cập nhật** sau khi cài xong. |

---

## 🚀 Cài đặt nhanh

1. Tải tệp **[MultiScreenRecorder-Setup-v1.2.1.exe](https://github.com/khang004/MultiScreenRecorder/releases/download/v1.2.1/MultiScreenRecorder-Setup-v1.2.1.exe)**.
2. Mở bộ cài, chọn nhanh **ổ đĩa cài đặt** (kèm hiển thị dung lượng trống) rồi bấm **Cài đặt**.
3. Sau khi hoàn tất, bấm **Chạy app** để sử dụng ngay.

> 💡 **Cài là dùng ngay:** Bộ cài đã đóng gói sẵn **.NET 8 Runtime** và **FFmpeg**, cài vào thư mục người dùng (`%LocalAppData%\Programs\MultiScreenRecorder`) — **không cần quyền Admin**, không cần cài thêm phần mềm phụ.

---

## ⌨️ Phím tắt & Sử dụng

| Phím tắt | Chức năng |
| :--- | :--- |
| `Ctrl + Alt + 1` | Bắt đầu / Dừng quay **Màn hình 1** |
| `Ctrl + Alt + 2` | Bắt đầu / Dừng quay **Màn hình 2** |
| `Ctrl + Alt + 3` | Bắt đầu / Dừng quay **Màn hình 3** |
| `F9` *(tùy chỉnh `F1–F12`)* | **Dừng tất cả** màn hình đang quay cùng lúc |

### Mẹo tách tiếng khi quay 2 giả lập (BlueStacks & LDPlayer) & dùng Micro rời
1. Mở cả 2 giả lập trên 2 màn hình và cho mỗi bên phát tiếng.
2. Trên mỗi thẻ màn hình trong app, bấm nút **`↻`** cạnh ô **Âm thanh ứng dụng** rồi chọn đúng tiến trình của từng giả lập.
3. Nếu cần thu giọng nói, vào **⚙ Cài đặt → 🎙 Micro** để chọn Micro rời (hoặc để mặc định), sau đó tích **`🎙 Thu âm Micro`** trên màn hình mong muốn.
4. Bấm **BẮT ĐẦU QUAY** — nếu giả lập tắt giữa chừng hoặc loa/tai nghe Bluetooth ngắt kết nối, video vẫn tiếp tục ghi và lưu bình thường.

---

## ⚙️ Yêu cầu hệ thống

- **Hệ điều hành:** Windows 10 (2004 trở lên) hoặc Windows 11 (64-bit).
- **GPU:** Khuyến nghị NVIDIA (hỗ trợ `h264_nvenc` để quay mượt 60 FPS), hoặc CPU bất kỳ (tự động dùng `libx264`).
- **Thư mục lưu mặc định:** `Videos\MultiScreenRecorder` (có thể đổi trong **⚙ Cài đặt → 📁 Thư mục**).
- **Cài đặt cá nhân:** Lưu tự động tại `%AppData%\MultiScreenRecorder\settings.json` (được giữ nguyên khi cập nhật; có tùy chọn xóa khi gỡ cài đặt).

---

## 📄 Giấy phép FFmpeg (GPLv3)

Bộ cài đi kèm `ffmpeg.exe` (`ffmpeg-9.1-full_build` từ gyan.dev, phát hành theo giấy phép **GPLv3**) cùng đầy đủ tệp `LICENSE` và `README.txt` trong thư mục cài đặt ứng dụng.  
Mã nguồn FFmpeg tương ứng: [gyan.dev/ffmpeg/builds](https://www.gyan.dev/ffmpeg/builds/) · [ffmpeg.org/download.html](https://ffmpeg.org/download.html).