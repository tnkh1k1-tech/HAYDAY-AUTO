# HayDay ADB Test

Công cụ Windows để đánh dấu vị trí trong scrcpy và gửi thao tác chạm qua ADB.

## Chạy từ mã nguồn

1. Mở `HayDay-Adb-Test.sln` bằng Visual Studio 2022 rồi bấm F5.
2. Nếu Visual Studio báo thiếu .NET Framework 4.8, cài bản 4.8 Developer Pack rồi mở lại solution.
3. Đảm bảo PowerShell nhận lệnh `adb devices -l` và đã kết nối scrcpy với điện thoại. Nếu vừa thêm ADB vào PATH, mở lại Visual Studio.
4. Mở Hay Day, chọn **Bật ghi** rồi đưa chuột vào scrcpy. Bấm **F6** hoặc **Ctrl + Shift + M** để đánh dấu điểm.

Có thể build từ PowerShell với `dotnet build .\HayDay-Adb-Test.sln`.
