# HayDay ADB Test

Công cụ Windows ghi các điểm bấm chuột trong scrcpy và phát lại thao tác chạm qua ADB.

## Chạy từ mã nguồn

1. Tại thư mục repo, chạy `dotnet run --project .\app\HayDay-Adb-Test.csproj`. Nếu dùng Visual Studio 2022, mở `HayDay-Adb-Test.sln` rồi bấm F5.
2. Nếu build báo thiếu .NET Framework 4.8, cài bản 4.8 Developer Pack.
3. Kiểm tra `adb devices -l` và kết nối scrcpy với điện thoại.
4. Khi đang ở scrcpy, bấm **Ctrl + Alt + R** để bật ghi. Đợi thông báo **ĐANG GHI**, rồi bấm chuột trong hình game. Mỗi lần nhấn lưu một tọa độ để phát lại dưới dạng chạm.
5. Bấm **Ctrl + Alt + R** lần nữa để dừng ghi. Đưa game về màn hình ban đầu rồi chọn **Chạy một lượt** trong tool.

## Mở lại bản ghi

Tool tự lưu các điểm theo thứ tự và thời gian chờ giữa các điểm trên máy tính. Khi mở tool, danh sách tự nạp lại. **Xóa hết** sẽ xóa các điểm trong bản ghi đã lưu.
