# HayDay ADB Test

Công cụ Windows ghi bấm và kéo chuột trong scrcpy rồi phát lại các bước trên điện thoại.

## Chạy từ mã nguồn

1. Tại thư mục repo, chạy `dotnet run --project .\app\HayDay-Adb-Test.csproj`. Nếu dùng Visual Studio 2022, mở `HayDay-Adb-Test.sln` rồi bấm F5.
2. Nếu build báo thiếu .NET Framework 4.8, cài bản 4.8 Developer Pack.
3. Kết nối scrcpy với điện thoại. Tool tự dò ADB một lần khi mở và tự chọn nếu chỉ thấy một thiết bị. Nếu cắm hoặc đổi điện thoại sau khi mở, bấm **Tìm điện thoại** để dò lại.

Giao diện chính hiển thị kết nối điện thoại, **Số lượt**, **Bán 10 lúa · 1 xu**, **Bán đến khi đầy**, **Cào lúa**, **Gieo lúa** và **Dừng**. Bấm **Công cụ** để mở quét quầy, chụp ảnh, ghi và phát lại thao tác cùng danh sách bản ghi.

### Mở Hay Day qua USB với hình rõ hơn

Đóng cửa sổ scrcpy đang mở, rồi chạy `.\Mo-HayDay-USB-Ro.cmd` từ thư mục repo. Kéo thanh tiêu đề để di chuyển cửa sổ. Lệnh dùng H.264 ở 20 Mbps, tối đa 60 FPS và độ phân giải gốc nếu bộ mã hóa hỗ trợ. Cấu hình này giúp giảm mờ do nén khi đóng quầy hoặc di chuyển camera. Lệnh cũng tắt âm thanh và màn hình điện thoại.

## Lưu và dùng lại bản ghi

- Tool tự lưu bản đang làm. Khi mở lại, danh sách bước và thời gian chờ được nạp lại.
- Khi đã dừng ghi, chọn **Lưu bản ghi…** để giữ một bản riêng, ví dụ `BanHang.xml`. Chọn **Mở bản ghi…** để đưa bản đó trở lại danh sách. Tool đọc được cả bản ghi chỉ có điểm bấm của v8.
- Chọn **Xóa hết** để xóa danh sách đang làm. Các tệp đã lưu riêng vẫn giữ nguyên.

## Ghi và phát lại thao tác kéo

- Trong scrcpy, bấm **Ctrl + Alt + R**, đợi **ĐANG GHI**, rồi bấm hoặc giữ chuột trái và kéo như bình thường. Một lần kéo tạo một bước **Kéo**, kể cả khi đổi hướng. Nếu bắt đầu trong hình game rồi rê ra ngoài, tool lưu đường kéo đến mép hình.
- Bấm **Ctrl + Alt + R** lần nữa để dừng ghi. Đưa game về trạng thái ban đầu rồi chọn **Thử bước đã chọn** hoặc **Chạy một lượt**.
- Khi chạy bước kéo, giữ cửa sổ scrcpy ở phía trước. Bấm **Ctrl + Alt + R** để dừng phát lại.

## Tìm ô trống trong quầy

- Mở quầy tiếng Việt rồi bấm **Quét quầy** để xem số ô nhận diện được thuộc mỗi trạng thái. Kết quả hiển thị ảnh ADB và khoanh xanh những ô trống nhận diện được.
- Bấm **Mở ô trống** để quét ảnh mới và bấm một ô có dấu hiệu **Tạo mặt hàng mới**. Sau đó chọn hàng, số lượng và giá trong game.
- Chọn **Số lượt** từ 1 đến 20 rồi bấm **Bán 10 lúa · 1 xu**. Mặc định là 10 lượt. Với ô **Đã bán**, tool thu tiền rồi đăng lúa ngay vào ô vừa trống. Với ô trống sẵn, tool đăng lúa trực tiếp. Mỗi lô đăng thành công tính một lượt. Khi còn thiếu lượt, tool kéo ngang tìm thêm ô. Nếu màn hình đặt giá đang mở, tool xử lý lô đó trước. Tool chỉ bấm **Đưa ra bán** sau khi xác nhận **Lúa mì**, số lượng **10** và giá **1 xu**.
- **Bán đến khi đầy** dùng cùng cách thu tiền và đăng lại từng ô như **Bán 10 lúa · 1 xu**. Tool xử lý khung đang thấy trước rồi duyệt các cột còn lại đến khi hết ô phù hợp. Dòng trạng thái hiển thị số ô đã thu tiền và số lô đã đăng. Bấm **Dừng** để kết thúc lượt.
- Khi chạy hai nút bán qua USB, tool ưu tiên gửi các cú chạm qua kênh điều khiển scrcpy 5.0.1. Nếu không mở được kênh này, tool dùng ADB. Tool có thể tạm thu nhỏ cửa sổ điều khiển nếu hai cửa sổ chồng lên nhau. Nếu ảnh chưa xác nhận được thao tác hoặc cửa sổ bị che, tool chụp lại qua ADB. Bấm **Ctrl + Alt + R** để dừng lượt bán. Tool hiển thị thời gian cùng số lần xác nhận qua scrcpy nếu đã dùng.
- **Nhịp bán ×** mặc định là 3 mỗi khi mở tool. Khi dùng **Bán 10 lúa · 1 xu** qua USB, khoảng chờ từ thu tiền đến mở ô ở mức ×1, ×2 và ×3 lần lượt là 115, 95 và 80 ms. Nếu ảnh cho thấy cần thu tiền lại, lượt thử đó dùng 115 ms. Log ghi nhịp đã chọn và thời gian chờ thực tế.
- Sau khi bán, rê chuột vào dòng kết quả để xem thời gian kiểm tra đầu lượt, thời gian kéo ngang và thời gian từng lô. Tool ưu tiên đọc các ô từ scrcpy khi quầy đã dừng trượt. Nếu Android hỗ trợ dịch vụ chạm trực tiếp thì phiên ADB dùng dịch vụ đó.
- Mỗi lần bấm nút bán, tool ghi diễn biến và thời gian từng bước vào `%LOCALAPPDATA%\HayDay-Adb-Test\sale-latest.log`. File chứa lượt gần nhất. Mở từ PowerShell bằng `Get-Content "$env:LOCALAPPDATA\HayDay-Adb-Test\sale-latest.log" -Encoding UTF8`.
- Trong lượt bán, có thể dùng cửa sổ khác nếu toàn bộ hình game scrcpy vẫn nhìn thấy. Nếu di chuyển hoặc đổi kích thước scrcpy, tool đối chiếu lại khung mới với ảnh ADB. Log ghi rõ khi scrcpy bị che, thu nhỏ hoặc không chụp được.
- Nếu scrcpy chưa xác nhận được giá 1 xu nhưng ảnh ADB xác nhận được, tool lưu một cặp ảnh cắt vùng giá `price-scrcpy.png` và `price-adb.png` trong cùng thư mục. Dòng log **Đã lưu cặp ảnh vùng giá** cho biết cặp ảnh thuộc lượt vừa chạy.

## Mẫu bán hàng

- Mở bản ghi bán hàng đã thử thành công rồi bấm **Lưu mẫu bán**. Mẫu giữ đúng thứ tự các bước, kích thước màn hình và thời gian chờ đã ghi.
- Đưa game về màn hình ban đầu của mẫu rồi bấm **Chạy mẫu bán**. Mẫu vẫn giữ nguyên khi dùng bản ghi khác để cào lúa.

## Cào và gieo lúa riêng

- **Cào lúa** quét các cụm lúa chín trong khung trước khi kéo cào một lượt. Sau đó tool báo kết quả kiểm tra, kể cả khi còn lúa chín. **Thử cào 2 ngón** áp dụng khi ruộng có một cụm đủ rộng.
- **Gieo lúa** nhận diện đất trống và kiểm tra mạ sau khi gieo. Nếu ruộng vẫn ở cùng khung với lượt cào vừa xác nhận, tool có thể dùng lại mốc ruộng. Có thể dùng nút này sau khi cào bằng tay.

Mở scrcpy ở màn hình ngang và đưa ruộng cần xử lý vào khung. Hai nút tự động gửi đường kéo trực tiếp tới điện thoại. Dùng bộ scrcpy 5.0.1 đã giải nén đầy đủ, có tệp `scrcpy-server` cạnh `scrcpy.exe`. Bấm **Dừng** hoặc **Ctrl + Alt + R** để dừng.

Log hai bước nằm trong `%LOCALAPPDATA%\HayDay-Adb-Test`, lần lượt là `harvest-latest.log` và `plant-latest.log`.

## Cào theo mẫu

1. Ghi một bản có ít nhất một bước **Kéo** rồi bấm **Lưu mẫu cào lúa** trong mục **Công cụ**.
2. Khi lúa chín, đưa ruộng về vị trí và mức zoom lúc ghi, rồi bấm **Cào theo mẫu** trong mục **Công cụ**.
