# HayDay ADB Test

Công cụ Windows ghi bấm và kéo chuột trong scrcpy rồi phát lại các bước trên điện thoại.

## Chạy từ mã nguồn

1. Tại thư mục repo, chạy `dotnet run --project .\app\HayDay-Adb-Test.csproj`. Nếu dùng Visual Studio 2022, mở `HayDay-Adb-Test.sln` rồi bấm F5.
2. Nếu build báo thiếu .NET Framework 4.8, cài bản 4.8 Developer Pack.
3. Kiểm tra `adb devices -l` và kết nối scrcpy với điện thoại.

## Lưu và dùng lại bản ghi

- Tool tự lưu bản đang làm. Khi mở lại, danh sách bước và thời gian chờ được nạp lại.
- Khi đã dừng ghi, chọn **Lưu bản ghi…** để giữ một bản riêng, ví dụ `BanHang.xml`. Chọn **Mở bản ghi…** để đưa bản đó trở lại danh sách. Tool đọc được cả bản ghi chỉ có điểm bấm của v8.
- Chọn **Xóa hết** để xóa danh sách đang làm. Các tệp đã lưu riêng vẫn giữ nguyên.

## Ghi và phát lại thao tác kéo

- Trong scrcpy, bấm **Ctrl + Alt + R**, đợi **ĐANG GHI**, rồi bấm hoặc giữ chuột trái và kéo như bình thường. Một lần kéo tạo một bước **Kéo**, kể cả khi đổi hướng.
- Bấm **Ctrl + Alt + R** lần nữa để dừng ghi. Đưa game về trạng thái ban đầu rồi chọn **Thử bước đã chọn** hoặc **Chạy một lượt**.
- Khi chạy bước kéo, giữ cửa sổ scrcpy ở phía trước. Bấm **Ctrl + Alt + R** để dừng phát lại.

## Tìm ô trống trong quầy

- Mở quầy tiếng Việt rồi bấm **Quét quầy** để xem số ô nhận diện được thuộc mỗi trạng thái.
- Bấm **Mở ô trống** để quét ảnh mới và bấm một ô có dấu hiệu **Tạo mặt hàng mới**. Sau đó chọn hàng, số lượng và giá trong game.
