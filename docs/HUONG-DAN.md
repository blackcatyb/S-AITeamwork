# Hướng dẫn sử dụng S-AITeamwork

[Giới thiệu chung](../README.md) · [English](USER-GUIDE.md)

Ứng dụng Windows giao việc cho Claude, ChatGPT (Codex) và Google Antigravity. AI làm trực tiếp trên một thư mục trong máy bạn.

## Cài và mở ứng dụng

- **Cài vào máy:** chạy `bo-cai\S-AITeamwork-Setup-<phiên bản>.exe` (khoảng 180 MB), mở bằng lối tắt trong menu Start hoặc ngoài màn hình. Không cần quyền quản trị, chọn được thư mục cài.
- **Cài một lần là đủ:** bộ cài có ba ô riêng cho **Claude**, **ChatGPT**, **Antigravity**, đánh dấu sẵn cả ba. Bỏ dấu ở công cụ bạn không cần. Công cụ nào máy đã có thì bộ cài bỏ qua. **ChatGPT có sẵn trong bộ cài**, không cần tải (chiếm khoảng 600 MB sau khi cài). Claude và Antigravity được tải bản chính hãng lúc cài (cần mạng, mỗi công cụ vài trăm MB), vì Google không cho phân phối lại và Claude có điều kiện riêng. Bộ cài nhớ lựa chọn cho lần nâng cấp sau. Cài xong chỉ còn đăng nhập. Hủy hoặc mất mạng thì ứng dụng vẫn được cài, bạn cài công cụ sau trong ứng dụng.
- **Nâng cấp ngay trong ứng dụng** (từ bản 1.19.0): có bản mới thì cuối cột trái hiện dòng báo. Xem mục [Cập nhật ứng dụng](#cập-nhật-ứng-dụng).
- **Nâng cấp bằng tay:** chạy bộ cài mới, không cần gỡ bản cũ. Ứng dụng đang mở thì bộ cài nhắc bạn tắt trước. Đang dùng bản 1.18.0 trở về trước thì cần làm cách này một lần.
- **Gỡ cài đặt:** vào **Cài đặt Windows > Ứng dụng**, chọn S-AITeamwork. Dự án, trò chuyện và bản sao lưu được giữ lại.
- **Dùng không cần cài:** bấm đúp `publish\S-AITeamwork.exe`. Có thể chép riêng file này đi nơi khác.
- Không cần cài .NET, vì file `.exe` đã có sẵn mọi thứ để chạy (khoảng 150 MB). Cần Windows 10 bản 1809 trở lên, 64-bit.
- Muốn xem thử mà không gọi AI: bấm đúp `Chay gia lap.cmd`. Nút **Chọn tình huống** ở góc trên giúp thử các trường hợp lỗi.

## Bắt đầu

1. **Cài công cụ AI**, nếu bộ cài chưa làm giúp. Cần ít nhất một trong ba. Thẻ nào chưa cài thì bấm **Cài tự động**: ứng dụng nhờ winget của Windows tải bản chính hãng, Windows có thể hỏi quyền cài thêm thư viện đi kèm. Khi tải, thẻ hiện số MB do winget báo; winget không báo thì chỉ ghi "Đang tải". Bấm **Hủy** được khi đang tải; lúc đang chép vào máy thì nút bị khóa để không để lại bản cài dở. Muốn tự cài thì bấm **Hướng dẫn**, cài từ trang của hãng, rồi bấm **Làm mới**.
   **Máy không có winget** thì cả ứng dụng lẫn bộ cài làm lần lượt: thử bật lại winget có sẵn trong Windows; chưa được thì mở Microsoft Store để bạn cài App Installer, có winget là tự cài tiếp; máy không có Store (ví dụ Windows LTSC) thì cho bạn xem lệnh cài chính thức của hãng, bạn đồng ý mới chạy trong một cửa sổ PowerShell nhìn thấy được. Muốn dừng lệnh của hãng thì đóng cửa sổ đó.
   Công cụ bị hỏng hoặc cài dở thì thẻ hiện nút **Cài lại**: ứng dụng tải bản mới và cài đè. **Thử lại** chỉ kiểm tra lại, không tải gì. File bạn tự chọn trong **Cài đặt** thì không cài lại được, hãy chọn file khác.
   **Có bản mới:** khi mở ứng dụng hoặc bấm **Làm mới**, thẻ hiện dòng "Có bản mới ..." nếu winget có bản cao hơn bản đang dùng. Bấm **Cập nhật** và đồng ý thì mới tải, ứng dụng không tự cập nhật. AI đang chạy, hoặc công cụ đang mở ở cửa sổ khác, thì phải chờ xong. Chỉ báo cho công cụ cài bằng winget (gồm **Cài tự động** và bộ cài) và bản ChatGPT kèm bộ cài; bản cài kiểu khác tự cập nhật hoặc cập nhật theo cách của nó.
2. **Đăng nhập.** Bấm **Đăng nhập** trên thẻ, đăng nhập ở trình duyệt, rồi quay lại. Ứng dụng tự nhận biết và không bao giờ hỏi mật khẩu. Khi chưa có dự án, trang **Kết nối tài khoản AI** hiện sẵn ở giữa. Bấm **Hướng dẫn sử dụng** ở cuối trang đó để mở bài hướng dẫn này.

   ![Trang Kết nối tài khoản AI](images/sign-in-vi.png)

3. **Chọn thư mục.** Bấm **+ Dự án mới**, hoặc **Mở thư mục có sẵn**, hoặc kéo thư mục vào cột trái.
4. **Nhập yêu cầu** rồi nhấn Enter. Shift+Enter để xuống dòng.
5. **Đính kèm file** nếu cần: kéo một hay nhiều file thả vào bất kỳ chỗ nào của khung trò chuyện, dán ảnh, hoặc bấm **Đính kèm**. Mỗi file tối đa 25 MB, phải là loại mà AI bạn chọn đọc được. Thả thư mục thì không nhận.

## Ba chế độ

- **Nhanh**: một AI sửa file ngay. Hợp với việc nhỏ.
- **Đầy đủ**: lập kế hoạch, chờ bạn bấm **Chạy tiếp**, viết code và tạo ảnh cùng lúc, rà soát, rồi sửa lỗi. Trước khi bạn duyệt, chưa có file nào bị đổi. Mỗi yêu cầu thường tốn từ 4 đến 8 lượt gọi AI.
- **Chia nhóm**: nhiều AI cùng làm một sản phẩm. Xem mục dưới.

Dưới ô nhập, bạn chọn công cụ, mô hình và mức sử dụng riêng cho từng việc: viết code, tạo ảnh, rà soát. Bấm nút một lần để mở bảng chọn, bấm lần nữa để đóng.

Bước nào hỏng thì các bước đã xong vẫn được giữ. Bấm **Chạy lại bước ...** hoặc **Tạo lại ảnh thiếu**. Có thể đổi công cụ trước khi bấm.

Sau mỗi lần chạy, AI đưa ra vài **gợi ý tin nhắn tiếp theo** ngay trên ô nhập. Bấm vào gợi ý để đưa nó vào ô nhập, sửa thoải mái rồi mới gửi. Gợi ý được viết kèm trong câu trả lời nên không tốn thêm lượt gọi. Tắt được trong **Cài đặt > Chung**.

Kết quả rà soát có **góp ý nhỏ** thì mỗi góp ý có một ô chọn. Chọn mục cần sửa rồi bấm **Sửa mục đã chọn**: AI viết code sửa đúng các mục đó ở chế độ Nhanh, tốn 1 lượt gọi. Không chọn thì ứng dụng chỉ ghi lại như trước.

## Khi AI hết hạn mức

Cả ba chế độ đều tự làm tiếp việc dở khi hạn mức được đặt lại, bạn không phải bấm gì. File AI đã viết được giữ, AI đọc lại rồi làm nốt.

- **Nhanh** và **Đầy đủ**: khối tiến độ ghi giờ sẽ làm tiếp, kèm nút **Thôi chờ**. Không muốn chờ thì đổi AI dưới ô nhập, rồi bấm **Làm tiếp** hoặc **Chạy lại bước ...** Nhiều AI cùng hết thì chờ tới giờ muộn nhất.
- Phần làm tiếp có bản sao lưu riêng, nên muốn bỏ hết thì bấm Hoàn tác hai lần. Chế độ Chia nhóm vẫn chỉ cần một lần.
- Hết hạn mức lúc lập kế hoạch thì ứng dụng lập nốt kế hoạch rồi vẫn chờ bạn duyệt.
- **Thông báo của Windows** hiện khi một AI hết hạn mức và khi việc dở được làm tiếp xong, nếu bạn đang ở cửa sổ khác hoặc ứng dụng nằm dưới khay. Bấm vào thông báo để mở ứng dụng.
- Tắt được cả hai trong **Cài đặt > Công cụ AI > Khi AI hết hạn mức**.

Ứng dụng phải đang mở thì mới tự làm tiếp được. Nên bật **Tự khởi động cùng Windows** và **Bấm nút đóng thì vẫn chạy nền dưới khay** trong **Cài đặt > Chung**.

## Gửi tiếp khi AI đang làm

Không cần chờ AI làm xong mới gửi. Chọn cách xử lý trong **Cài đặt > Chung > Khi gửi tin lúc AI đang làm**:

- **Chờ lượt** (mặc định): làm xong việc đang chạy rồi mới làm tin nhắn mới. Gửi thêm vài tin thì chúng được gộp thành một. Muốn đổi ý, bấm **Chuyển hướng ngay**.
- **Chuyển hướng**: ứng dụng dừng AI, giữ những file đã viết, rồi cho AI làm tiếp theo tin nhắn mới. Lần chạy cũ ghi **Đã chuyển hướng** và có bản sao lưu riêng, nên muốn bỏ hết thì bấm Hoàn tác hai lần.

Chuyển hướng khi đang lập kế hoạch thì kế hoạch được lập lại. Chuyển hướng khi đang viết code thì giữ kế hoạch cũ và làm thêm ý mới. Chế độ Chia nhóm luôn chờ lượt.

## Quyền của AI trong thư mục dự án

Nút **Quyền** dưới ô nhập, đặt riêng cho từng dự án:

![Bảng chọn quyền](images/access-vi.png)

| Mức | AI được làm gì |
|---|---|
| **Chỉ sửa file** (mặc định) | Tạo và sửa file trong thư mục dự án |
| **Toàn quyền** | Thêm: xóa file, chạy lệnh, cài thư viện, chạy kiểm thử |
| **Toàn quyền và thử sản phẩm** | Thêm: mở sản phẩm, chụp cửa sổ, bấm chuột, gõ phím để tự kiểm tra |

- Tăng quyền thì ứng dụng hỏi lại, giảm quyền thì không hỏi. Bước lập kế hoạch, rà soát và tạo ảnh không bao giờ có quyền này. Trong chế độ Chia nhóm, chỉ bước ghép và sửa lỗi được thử sản phẩm.
- **ChatGPT**: lệnh chạy trong vùng cách ly của OpenAI, chỉ ghi được trong thư mục dự án.
- **Claude**: Anthropic xét từng lệnh và chặn lệnh nguy hiểm, nhưng trên Windows **không có hàng rào cứng** giữ lệnh trong thư mục. Dự án có dữ liệu quan trọng thì nên để **Chỉ sửa file**.
- **Antigravity**: vẫn chỉ sửa file. Phần tự chạy lệnh an toàn của Google cần Windows 11 bản 24H2 trở lên.
- Hoàn tác chỉ đưa lại được file trong thư mục dự án, không hoàn tác được những gì lệnh làm bên ngoài.

Khi thử sản phẩm, AI chỉ mở được trang `.html` hoặc file `.exe` trong thư mục dự án, và địa chỉ `localhost`. Trang web mở bằng Microsoft Edge ở cửa sổ ẩn danh riêng, không dính tới trình duyệt của bạn. AI chỉ thao tác trong cửa sổ đó, không dùng được phím Windows, Alt hay dán từ bộ nhớ tạm. Con trỏ chuột của bạn sẽ tự di chuyển trong lúc thử, bấm **Dừng** để ngắt.

## Chia nhóm

S-AI Teamwork chia một sản phẩm thành 2 đến 5 phần cho nhiều AI. Bấm bắt đầu là mọi AI cùng làm một lúc, mỗi phần trong một bản sao riêng của dự án. Sau đó trưởng nhóm ghép lại, một AI rà soát, và lỗi được trả về đúng AI đã làm phần đó.

1. Chọn **Quy trình: Chia nhóm**, chọn AI ở nút **Trưởng nhóm** (mặc định là Claude, mức Cao), rồi gửi yêu cầu.
2. Trưởng nhóm đọc dự án và đề xuất bảng phân công. Bước này tốn 1 đến 2 lượt gọi AI. Nếu yêu cầu quá nhỏ, trưởng nhóm khuyên dùng chế độ khác, bạn vẫn là người quyết định.

   ![Bảng phân công: mỗi dòng là một phần việc, bên phải là AI làm phần đó](images/team-assign-vi.png)

3. Đổi AI, mô hình hoặc mức ngay tại từng dòng. Dòng nào có AI chưa đăng nhập hoặc sắp hết hạn mức thì có cảnh báo.
   Bấm **+ AI dự phòng** ở dòng nào để chọn sẵn AI làm nốt phần đó khi AI chính hết hạn mức. Muốn đổi thì bấm vào ô **Dự phòng**, muốn thôi thì bấm **Bỏ AI dự phòng**.

   ![Phần đầu đã chọn ChatGPT làm AI dự phòng cho Claude](images/team-backup-vi.png)

4. Cột phải hiện **Quy ước chung**: những thứ các phần dùng chung.
5. **Sửa phân công** để đổi tên, việc, file, gộp hai phần, bỏ một phần, hoặc nhờ trưởng nhóm chia lại bằng lời.
6. Bấm **Bắt đầu làm**. Khối tiến độ hiện từng phần. Bấm vào tên phần để xem chi tiết, **Dừng phần này** hoặc **Làm lại phần này**.

Ứng dụng tự kiểm tra bảng: không file nào thuộc hai phần, đường dẫn phải nằm trong dự án, phần tạo ảnh phải giao cho AI tạo được ảnh. Bảng sai thì trưởng nhóm được sửa một lần, vẫn sai thì dừng.

Khi các phần đang làm:

- Tất cả các phần chạy cùng lúc, không phần nào chờ phần nào. Chỉ bước ghép và rà soát chờ các phần xong. Các phần khớp được với nhau nhờ **Quy ước chung**, nên hãy xem cột đó trước khi bấm bắt đầu.
- Nhiều AI chạy cùng lúc thì nhanh hơn nhưng hạn mức cũng giảm nhanh hơn, nhất là khi một AI nhận nhiều phần.
- Phần nào xong thì file của phần đó được chép ngay vào dự án. File ngoài phạm vi được giao thì không chép, chỉ ghi lại trong chi tiết của phần.
- Nếu bạn sửa đúng file đó trong lúc AI đang làm, ứng dụng không ghi đè mà hỏi: **Giữ bản của tôi**, **Dùng bản của AI** hoặc **Xem khác biệt**.
- Một phần lỗi không làm dừng các phần khác. Bấm **Làm tiếp các phần còn lại** để làm nốt những phần chưa xong, kể cả sau khi tắt rồi mở lại ứng dụng.
- **Hoàn tác** bỏ cả lần chạy một lượt, kể cả các phần đã làm lại.
- Bản sao riêng nằm trong thư mục `team` ở nơi lưu dữ liệu, tự dọn khi mọi phần xong hoặc khi bạn gửi yêu cầu mới. Bản sao lớn hơn 1 GB hoặc ổ đĩa sắp đầy thì ứng dụng hỏi trước.

Ghép, rà soát và sửa lỗi:

- Trước khi ghép, ứng dụng tự kiểm tra không tốn hạn mức: file còn thiếu hoặc rỗng, ảnh hỏng hoặc sai kích thước, chỗ trỏ tới file không tồn tại.
- Trưởng nhóm chỉ sửa chỗ nối và file dùng chung, không viết lại phần đã đúng. Bấm vào tên bước **Ghép sản phẩm** để xem đã chỉnh file nào và vì sao.
- Nếu quy ước chung không đủ, trưởng nhóm đề nghị quy ước mới và ứng dụng ghi rõ phần nào phải làm lại. Bạn chọn **Đồng ý, làm lại** (tốn thêm hạn mức) hoặc **Giữ quy ước cũ và ghép**.
- Người rà soát chỉ được đọc. Ứng dụng dựa vào tên file để biết lỗi thuộc phần nào rồi trả cho AI đã làm phần đó; lỗi nằm giữa hai phần thì trả cho trưởng nhóm. Góp ý nhỏ thì bạn chọn mục nào cần sửa.
- Hết số vòng sửa trong Cài đặt mà vẫn còn lỗi thì ứng dụng liệt kê lỗi, ghi **Chưa trọn vẹn**, và có nút **Sửa tiếp các lỗi còn lại**.
- Còn phần chưa xong thì không tự ghép. Bấm **Ghép phần đã có** nếu vẫn muốn ghép; ứng dụng cảnh báo sản phẩm sẽ thiếu gì trước khi làm.
- Cuối cùng có bản tóm tắt: mỗi AI đã làm gì, trưởng nhóm chỉnh gì, đã sửa lỗi nào, còn lỗi nào.

Khi một bước dừng dở:

- **Có AI dự phòng**: AI chính hết hạn mức thì AI dự phòng nhận ngay các file đang viết dở và làm nốt, không phải chờ. Chọn được cho từng phần, trưởng nhóm và người rà soát; AI dự phòng của một phần cũng nhận việc sửa lỗi của phần đó. Mỗi AI dự phòng chỉ dùng một lần trong một lần chạy. Nếu nó chưa đăng nhập hoặc cũng hết hạn mức thì ứng dụng chờ như bình thường.
- **Hết hạn mức thì tự làm tiếp**: đến giờ đặt lại, ứng dụng tự cho đúng AI đó làm tiếp, bạn không phải bấm gì. AI giữ các file đang viết dở và nhớ cuộc làm việc cũ, không làm lại từ đầu. Trong lúc chờ, các phần khác vẫn chạy.
- Hãng không báo giờ đặt lại thì cứ 30 phút ứng dụng thử lại một lần. Bấm **Thôi chờ** để bỏ hẹn, hoặc tắt hẳn trong **Cài đặt > Công cụ AI**. Đã bỏ hẹn thì nút **Chờ tới ... rồi làm tiếp** hiện lại.
- Hãy để ứng dụng mở, thu nhỏ xuống khay cũng được. Tắt ứng dụng thì hẹn vẫn còn: lần sau mở lại, đã qua giờ là ứng dụng làm tiếp ngay. Gửi yêu cầu mới trong cùng cuộc trò chuyện, hoàn tác, hoặc bấm **Dừng** thì bỏ hẹn.
- **Giao cho AI khác**: không muốn chờ thì chọn AI, mô hình, mức rồi bấm nút giao. AI mới nhận các file đang viết dở và làm nốt. Dùng được cho từng phần, bước ghép, bước rà soát và việc sửa lỗi, kể cả khi các phần khác đang chạy. Phần đã xong không phải làm lại. Ứng dụng không bao giờ tự đổi sang AI mà bạn chưa chọn.

  ![Claude hết hạn mức giữa chừng, giao phần đang dở cho ChatGPT](images/team-hand-vi.png)
- **Làm lại phần này**: bỏ phần viết dở và làm lại từ đầu. Dùng khi phần đó đi sai hướng.
- **Dừng**, tắt ứng dụng hay mất điện khi AI đang chạy: mở lại vẫn thấy đúng trạng thái. Bấm **Làm tiếp các phần còn lại** để làm nốt từ chỗ dở.

## Màu nút và độ rộng cột

- Tím là tạo mới, xanh dương là gửi, mở và đăng nhập, đỏ là dừng, cam là hoàn tác. Nút viền trơn là việc phụ hoặc hủy.
- Kéo đường ngăn giữa các cột để đổi độ rộng. Bấm đúp vào đường ngăn để về mặc định. Ứng dụng nhớ độ rộng cho lần mở sau.

## Xếp hàng chờ

Mỗi lúc chỉ chạy một yêu cầu. Gửi tiếp trong cùng cuộc trò chuyện thì xem mục **Gửi tiếp khi AI đang làm**. Gửi ở cuộc trò chuyện khác thì ứng dụng hỏi **Xếp hàng chờ** hay **Hủy**.

- Việc trước xong thì yêu cầu chờ tự chạy, theo thứ tự gửi. Kế hoạch đang chờ duyệt không chặn hàng.
- Mỗi cuộc trò chuyện giữ một yêu cầu chờ. Bấm **Bỏ khỏi hàng chờ** để đưa nội dung về ô nhập.
- Việc trước bị dừng hoặc lỗi thì hàng chờ **tạm giữ**. Tắt ứng dụng rồi mở lại cũng vậy. Bấm **Chạy yêu cầu này** khi bạn sẵn sàng.

## Hạn mức

Thanh trên mỗi thẻ là phần **còn lại**. Dưới 20% thì đổi màu và ghi "sắp hết". Không đọc được thì ghi "Không rõ" và không vẽ thanh. Số cũ có ghi "Số đã lưu, cập nhật lúc ...".

**Mức đã tốn:** cuối mỗi lần chạy có dòng ghi số lượt gọi từng AI và hạn mức trước, sau. Ví dụ "Claude: 3 lượt gọi. Hạn mức 5 giờ còn 93% → 92%". Nếu bạn dùng cùng tài khoản ở nơi khác trong lúc đó thì phần giảm gồm cả chỗ ấy.

**Nhắc bước chạy lâu:** một phần của Chia nhóm chạy từ 3 phút (bước của chế độ khác từ 5 phút) và lâu gấp 3 lần các phần còn lại thì ứng dụng gợi ý chọn mức nhẹ hơn. Ứng dụng chỉ nhắc, không tự đổi.

Muốn đăng xuất, bấm **Đã đăng nhập ▾** trên thẻ. Công cụ dòng lệnh đó cũng bị đăng xuất trên cả máy.

## Sao lưu và hoàn tác

- Trước mỗi lần chạy, ứng dụng sao lưu thư mục dự án và giữ 5 bản gần nhất. Không sao lưu được thì không chạy AI.
- **Hoàn tác** đưa thư mục về trước lần chạy gần nhất. File bị bỏ đi vào Thùng rác. File bạn tự sửa sau đó được cảnh báo riêng.
- Mỗi lần chạy lại có bản sao lưu riêng, nên muốn bỏ hết thì phải hoàn tác nhiều lần. Riêng chế độ Chia nhóm chỉ cần một lần.
- **Xem dung lượng:** mở **Cài đặt > Sao lưu**. Ở đó có dung lượng từng dự án và từng bản, chọn bản không cần rồi bấm **Đưa vào Thùng rác**. Sau đó không hoàn tác được lần chạy đó và các lần trước nó trong cùng dự án. Trong Thùng rác, mỗi bản là một thư mục có tên file thật, gồm những file mà các bản còn lại không giữ.
- **Không** sao lưu `.git`, `node_modules`, `bin`, `obj`, `vendor`, và file hay thư mục liên kết. Thay đổi trong đó không hiện trong danh sách và không hoàn tác được.

## Cài đặt

- **Chung**:
  - **Ngôn ngữ / Language**: **Tiếng Việt** hoặc **English**. Đổi xong thì ứng dụng hỏi để mở lại, vì ngôn ngữ mới chỉ áp dụng sau khi mở lại. Chọn English thì AI cũng được dặn trả lời bằng tiếng Anh. Bộ cài cũng có hai ngôn ngữ, chọn lúc cài lần đầu thì ứng dụng dùng luôn.
  - **Tự khởi động cùng Windows**, và **Nằm sẵn dưới khay** để không hiện cửa sổ lúc mở máy. Khi nằm dưới khay, ứng dụng vẫn kiểm tra tài khoản và làm tiếp việc dở.
  - **Bấm nút thu nhỏ thì ẩn xuống khay**, và **Bấm nút đóng thì vẫn chạy nền dưới khay**.
  - Chờ lượt hay chuyển hướng khi gửi tin lúc AI đang làm, gợi ý tin nhắn tiếp theo, báo khi ứng dụng có bản mới, nơi lưu dữ liệu.
  - Tự khởi động, thu nhỏ xuống khay và chạy nền mặc định tắt.
- **Giao diện**: chọn nền **Theo Windows**, **Sáng** hoặc **Tối**, và chủ đề màu Mặc định, Oải hương, Hồng phấn, Đào, Trời xanh, Kem bơ, Bạc hà, hoặc **Tự chọn** ba màu của riêng bạn. Bấm là xem thử ngay, bấm **Lưu** mới giữ lại. Màu chữ và viền tự tính theo để luôn dễ đọc; nút Dừng luôn đỏ, Hoàn tác luôn cam.
- **Công cụ AI**: đường dẫn từng công cụ, thời gian tối đa mỗi bước, tự chạy không cần duyệt kế hoạch, số vòng sửa lỗi (0 đến 3), tự làm tiếp khi hạn mức được đặt lại và thông báo của Windows (cả hai mặc định bật).
- **Sao lưu**: dung lượng bản sao lưu từng dự án, bỏ bớt bản không cần.
- **Giới thiệu**: phiên bản, nhà phát triển, liên hệ, tính năng, yêu cầu hệ thống. Bấm **Kiểm tra bản mới** để hỏi GitHub ngay. Bấm **Hướng dẫn** để mở trang này trong trình duyệt, đúng ngôn ngữ ứng dụng đang dùng (cần mạng).

![Thẻ Chung, có phần chọn ngôn ngữ](images/general-vi.png)

![Thẻ Giao diện](images/appearance-vi.png)

![Thẻ Giới thiệu, có nút Hướng dẫn](images/about-vi.png)

Khi ứng dụng nằm ở khay hệ thống, bấm biểu tượng để mở lại, hoặc bấm chuột phải rồi chọn **Thoát hẳn** để tắt.

## Cập nhật ứng dụng

![Dòng báo có bản mới ở cuối cột trái](images/update-vi.png)

1. Mỗi ngày một lần, ứng dụng hỏi GitHub xem có bản mới không. Có thì cuối cột trái hiện **Có bản mới**. Muốn xem ngay thì bấm **Kiểm tra bản mới** trong **Cài đặt > Giới thiệu**.
2. Bấm **Cập nhật**. Ứng dụng cho xem có gì mới và dung lượng (khoảng 190 MB). Bạn đồng ý thì mới tải.
3. Đang tải vẫn làm việc bình thường, bấm **Hủy** được. Mất mạng giữa chừng thì ứng dụng chờ, có mạng lại là tự tải tiếp phần còn lại. Tắt ứng dụng khi đang tải thì lần mở sau cũng tự tải nốt. Bấm **Hủy** thì ứng dụng thôi tự tải, muốn tải nốt thì bấm **Tải tiếp**. Phần đã tải được giữ lại một tuần. Ứng dụng chỉ tự tải đúng bản bạn đã đồng ý, có bản mới hơn thì hỏi lại.

   ![Chờ có mạng trở lại, và nút Tải tiếp](images/resume-vi.png)
4. Tải xong, ứng dụng so mã SHA-256 của file với mã trên GitHub. Không khớp thì xóa file và không cài.
5. Ứng dụng đóng lại, cài đè rồi tự mở lên. Dự án, trò chuyện và cài đặt được giữ nguyên. Nếu AI đang làm việc, bạn đang mở một cửa sổ như Cài đặt, cửa sổ ứng dụng đang ẩn, việc tải kéo dài hơn 15 phút, hoặc phải mở lại ứng dụng mới tải xong, thì ứng dụng chờ bạn bấm **Cài ngay** và báo bằng thông báo Windows.

   Đang bận thì chọn **Cài khi thoát**: ứng dụng tải ngay, nhưng chỉ cài lúc bạn thoát hẳn, và cài xong không tự mở lại. Đổi ý thì bấm **Cài ngay** hoặc **Thôi, để sau** ở cột trái. Thu nhỏ xuống khay không phải là thoát. Nếu bạn tắt máy mà chưa thoát ứng dụng thì lần này chưa cài, ứng dụng vẫn nhớ lựa chọn cho lần thoát sau.

   ![Bản mới chờ cài khi thoát](images/exit-vi.png)
6. Lần mở đầu sau khi cập nhật, ứng dụng hiện tóm tắt những thay đổi, gồm cả các bản bạn đã bỏ qua ở giữa. Cửa sổ này chỉ hiện một lần. Muốn xem lại thì bấm **Có gì mới** trong **Cài đặt > Giới thiệu**, không cần mạng. Ở đó có ô tìm kiếm: gõ tên chức năng để biết có từ bản nào, hoặc gõ số phiên bản. Bấm vào ảnh để xem ảnh to.

   ![Tìm một chức năng trong lịch sử](images/search-vi.png)

   ![Tóm tắt thay đổi sau khi cập nhật](images/whats-new-vi.png)

- Không muốn được báo: bỏ dấu **Báo khi S-AITeamwork có bản mới** trong **Cài đặt > Chung**. Khi đó ứng dụng không tự hỏi GitHub nữa.
- Đang dùng file `S-AITeamwork.exe` chép riêng, không qua bộ cài: ứng dụng mở bộ cài như bình thường để bạn chọn nơi cài. File cũ vẫn nằm chỗ cũ, sau đó hãy mở bằng lối tắt mới.

## Khi có sự cố

| Hiện tượng | Cách xử lý |
|---|---|
| Đã cài công cụ nhưng vẫn ghi "Chưa cài" | Bấm **Làm mới**. Vẫn không được thì chọn đường dẫn trong **Cài đặt**. |
| "You must install or update .NET" | Bạn đang mở file của bản cũ hoặc file trong thư mục mã nguồn `bin`. Hãy cài bằng file trong `bo-cai`, hoặc mở `publish\S-AITeamwork.exe`. |
| Nhanh hoặc Đầy đủ: hết hạn mức giữa chừng | Không cần làm gì, ứng dụng tự làm tiếp. Muốn xong sớm thì đổi công cụ dưới ô nhập, rồi bấm **Làm tiếp** hoặc **Chạy lại bước ...** |
| Không thấy thông báo của Windows | Thông báo chỉ hiện khi cửa sổ S-AI Teamwork không ở phía trước. Xem thêm chế độ **Tập trung** và mục **Thông báo** trong Cài đặt của Windows. |
| Chia nhóm: một phần hết hạn mức | Không cần làm gì, ứng dụng tự làm tiếp khi có lại hạn mức. Muốn xong sớm thì bấm **Giao cho AI khác**. |
| Chia nhóm: một phần báo **Lỗi** vì lý do khác | Bấm **Làm tiếp các phần còn lại** để làm nốt, **Làm lại phần này** để làm từ đầu, hoặc **Giao cho AI khác**. |
| Đã qua giờ hẹn mà chưa làm tiếp | Xem thẻ tài khoản của AI đó có ghi **Đã đăng nhập** không, và có việc nào khác đang chạy không. Hẹn sẽ chạy khi cả hai sẵn sàng. |
| Chia nhóm: ghi "Chưa có AI nào khác sẵn sàng" | Đăng nhập thêm một tài khoản ở cột trái. Phần tạo ảnh chỉ giao được cho AI tạo được ảnh. |
| Chia nhóm: một phần hoặc bước ghép ghi **Chờ bạn** | Bạn đã sửa file trong lúc AI làm. Bấm vào tên phần rồi chọn giữ bản nào. |
| Chia nhóm: bước ghép hoặc rà soát bị lỗi | Bấm **Ghép và rà soát** hoặc **Chạy lại bước Rà soát**, hoặc giao bước đó cho AI khác. Các phần đã xong không phải làm lại. |
| Đã bật Toàn quyền mà AI vẫn không chạy lệnh | Xem AI đang chọn ở nút **Viết code**. Antigravity chỉ sửa file. Claude cũng có thể từ chối một lệnh mà Anthropic cho là nguy hiểm. |
| Đang thử sản phẩm mà chuột tự chạy | Đó là AI đang bấm trong cửa sổ sản phẩm. Bấm **Dừng** để ngắt, cửa sổ đó tự đóng. |
| "Không tìm thấy thư mục" | Bấm **Chọn lại** nếu bạn đã đổi tên hoặc di chuyển thư mục. |
| Danh sách mô hình đã cũ | Sửa `models.json` trong nơi lưu dữ liệu (**Cài đặt > Mở thư mục này**), rồi mở lại ứng dụng. |
| Bấm mở mà không thấy cửa sổ mới | Ứng dụng chỉ mở một cửa sổ. Tìm cửa sổ đang nháy trên thanh tác vụ, hoặc biểu tượng ở khay hệ thống. |
| Bấm **Cập nhật** mà báo chưa cập nhật được | Kiểm tra mạng rồi bấm **Tải tiếp** (hoặc **Cập nhật**), hoặc bấm **Mở trang tải về** để tải bộ cài bằng trình duyệt. Bản đang dùng vẫn chạy bình thường. |
| Phần mềm diệt virus cảnh báo | Xem mục **Phần mềm diệt virus** bên dưới. |

## Dữ liệu và riêng tư

- Cài đặt, trò chuyện và bản sao lưu nằm trong `D:\AppData\S-AI Teamwork\`. Máy không có ổ D thì dùng ổ cứng khác, hoặc `C:\Users\<tên>\S-AI Teamwork`. Đổi được trong **Cài đặt**.
- Lần mở đầu của bản 1.1, dữ liệu cũ trong `%LOCALAPPDATA%\AITeam` được chép sang nơi mới. Ứng dụng hỏi trước khi đưa bản cũ vào Thùng rác.
- Đường dẫn nơi lưu và mục khởi động cùng Windows nằm trong registry của riêng bạn (HKCU). Windows vẫn dùng thư mục tạm của nó để giải nén vài thư viện của Microsoft khi mở file `.exe`.
- Ứng dụng không để lại file riêng nào trong thư mục dự án, không đọc mã đăng nhập, và không gửi thống kê.
- Khi tìm bản mới, ứng dụng chỉ đọc trang phát hành công khai trên GitHub và không gửi dữ liệu của bạn. GitHub vẫn thấy địa chỉ IP, như khi bạn mở một trang web. Tắt được trong **Cài đặt > Chung**.
- Nội dung bạn nhập và file trong dự án được gửi cho hãng AI bạn chọn. Đừng để mật khẩu hay khóa riêng trong thư mục dự án.

## Phần mềm diệt virus

- File `.exe` không nén, không làm rối mã, không cần quyền quản trị, có đủ tên và phiên bản. Việc cài công cụ AI do winget của Microsoft làm. Ứng dụng chỉ tải một loại file `.exe` là bộ cài của chính nó trên GitHub, khi bạn bấm **Cập nhật**, và kiểm tra mã SHA-256 trước khi chạy. Mã này phát hiện file hỏng hoặc bị đổi trên đường tải, không thay được chữ ký số. Chỉ khi máy không có winget và bạn đồng ý, lệnh cài của hãng mới chạy trong PowerShell; bước này có thể bị phần mềm diệt virus hỏi lại.
- File `.exe` và bộ cài **chưa có chữ ký số**, nên Windows SmartScreen, Avast, BKAV hay Kaspersky vẫn có thể hỏi hoặc chặn ở lần mở đầu. Cách giảm nhiều nhất là mua chứng thư ký mã.
- Bị báo nhầm thì gửi file cho hãng diệt virus để họ gỡ cảnh báo, không nên tắt phần mềm diệt virus.

## Những gì đã thử với AI thật

Chế độ Đầy đủ đã chạy với cả ba: Claude lập kế hoạch và viết code, ChatGPT tạo ảnh, Antigravity rà soát. Antigravity cũng đã viết code ở chế độ Nhanh.

Chế độ Chia nhóm đã chạy thật một lần (29/12/2026) với một trang đếm ngược nhỏ, 2 phần, không ảnh: Claude phân công, Claude và ChatGPT làm song song, Claude ghép, Antigravity rà soát. Hết 5 lượt chạy AI, khoảng 7 phút. Trang chạy đúng trong trình duyệt, và một lần Hoàn tác bỏ hết các file mới.

Các chức năng của bản 1.13.0 **chưa thử với AI thật**: chuyển hướng, gợi ý tin nhắn, toàn quyền, AI tự thử sản phẩm, sửa góp ý nhỏ, mức đã tốn. Bộ công cụ thử sản phẩm đã chạy thật trên máy với một trang mẫu: mở trang, bấm nút, gõ tiếng Việt, chụp cửa sổ, rồi đóng. Claude Code đã kết nối được với bộ công cụ này, Codex đã nhận cấu hình.

Cũng chưa thử với AI thật: vòng sửa lỗi sau rà soát, bấm Dừng giữa chừng, và trong chế độ Chia nhóm là phần tạo ảnh, trưởng nhóm phải sửa file khi ghép, đổi quy ước chung, giao cho AI khác, AI dự phòng, chạy từ 3 phần trở lên cùng lúc. Việc tự làm tiếp khi có lại hạn mức, ở cả ba chế độ, cũng vậy. Những việc này mới thử bằng giả lập.

Nút **Cài tự động** và bước cài công cụ trong bộ cài mới thử bằng giả lập; riêng việc đọc số MB và hủy khi đang tải đã thử với một gói winget thật. Các bước dành cho máy không có winget cũng mới thử bằng giả lập. Việc xem bản mới của công cụ AI đã thử với winget thật, còn nút **Cập nhật** trên thẻ công cụ mới thử bằng giả lập.

## Lịch sử cập nhật

**1.24.1** (30/12/2026)
- Sửa lỗi bấm chọn công cụ thì bảng nhảy sang công cụ khác, ví dụ phần **Rà soát** luôn quay về Antigravity.

**1.24.0** (29/12/2026)
- Tự tải nốt bản mới bạn đã đồng ý: có mạng lại hoặc mở lại ứng dụng là tải tiếp, không cần bấm. Ứng dụng chờ mạng bao lâu cũng được, không báo lỗi sau 10 phút nữa.
- Mở lại rồi mới tải xong, hoặc tải lâu hơn 15 phút, thì ứng dụng báo và chờ bạn bấm **Cài ngay**, không tự đóng.
- Bấm **Hủy** thì thôi tự tải, và bản mới hơn vẫn phải hỏi lại bạn.

**1.23.0** (29/12/2026)
- Tải nối tiếp bản mới: mất mạng giữa chừng thì ứng dụng tự chờ rồi tải tiếp phần còn lại, không tải lại từ đầu.
- Bấm **Hủy**, tắt ứng dụng hay mất mạng quá lâu thì phần đã tải vẫn được giữ, sau đó bấm **Tải tiếp**.
<!-- ảnh: resume-vi.png | Đang chờ có mạng trở lại, và nút Tải tiếp -->

**1.22.0** (29/12/2026)
- Thông báo Windows khi bản mới tải xong mà cửa sổ đang ẩn. Lúc đó ứng dụng chờ bạn bấm **Cài ngay**, không tự đóng rồi mở lại.
- Bấm vào ảnh trong **Có gì mới** để xem ảnh to.
- Ô tìm kiếm trong **Có gì mới**: gõ tên chức năng, có dấu hay không dấu, để biết có từ bản nào.
<!-- ảnh: search-vi.png | Tìm một chức năng trong cửa sổ Có gì mới -->

**1.21.0** (29/12/2026)
- Thêm nút **Có gì mới** trong **Cài đặt > Giới thiệu** để xem lại thay đổi của từng phiên bản, không cần mạng.
- **Cài khi thoát**: tải bản mới ngay, nhưng chỉ cài lúc bạn thoát ứng dụng, không ngắt việc đang làm.
- Bộ cài đã tải xong được giữ lại khi mở lại ứng dụng, không phải tải lần nữa.
- Cửa sổ Có gì mới có ảnh minh họa cho chức năng lớn.
- Sửa lỗi: cửa sổ đọc bài dài mở ra cao hơn màn hình.
<!-- ảnh: exit-vi.png | Bản mới chờ cài khi thoát, ở cuối cột trái -->

**1.20.0** (29/12/2026)
- Cập nhật xong, lần mở đầu hiện tóm tắt những thay đổi, gồm cả các bản bạn đã bỏ qua ở giữa.
- Cửa sổ đọc nội dung tự vừa với độ dài của bài.

**1.19.0** (29/12/2026)
- Báo khi S-AITeamwork có bản mới trên GitHub. Bấm **Cập nhật** thì ứng dụng mới tải, kiểm tra file, cài đè rồi tự mở lại.
- Thêm nút **Kiểm tra bản mới** trong **Cài đặt > Giới thiệu**, và ô tắt thông báo trong **Cài đặt > Chung**.
<!-- ảnh: update-vi.png | Dòng báo có bản mới và cửa sổ hỏi trước khi cập nhật -->

**1.18.0** (29/12/2026)
- Thêm nút **Hướng dẫn sử dụng** ở trang **Kết nối tài khoản AI**, để người mới mở lần đầu thấy ngay.
- Phần Chia nhóm trong hướng dẫn có ảnh: bảng phân công, chọn AI dự phòng, giao việc cho AI khác.

**1.17.0** (29/12/2026)
- Thêm nút **Hướng dẫn** trong **Cài đặt > Giới thiệu**, mở đúng trang hướng dẫn theo ngôn ngữ đang dùng.
- Hướng dẫn có ảnh minh họa cho phần đăng nhập, chọn quyền và cài đặt.
- Sửa lỗi: khi chuyển hướng hoặc chạy hàng chờ, có một khoảnh khắc rất ngắn mà việc khác có thể chen vào chạy chồng lên.

**1.16.0** (29/12/2026)
- Chọn ngôn ngữ **Tiếng Việt** hoặc **English** trong **Cài đặt > Chung**. Cả ứng dụng, thông báo và bộ cài đều có hai ngôn ngữ.
- Phát hành mã nguồn mở theo giấy phép MIT, có trang giới thiệu song ngữ trên GitHub.
<!-- ảnh: general-vi.png | Chọn ngôn ngữ trong Cài đặt -->

**1.15.0** (29/12/2026)
- Chế độ **Nhanh** và **Đầy đủ** cũng tự làm tiếp khi hạn mức được đặt lại, kể cả sau khi tắt rồi mở lại ứng dụng.
- Thông báo của Windows khi một AI hết hạn mức và khi việc dở được làm tiếp xong.
- Chia nhóm: chọn sẵn **AI dự phòng** cho từng phần, trưởng nhóm và người rà soát.
- Cài đặt: phần khởi động và khay hệ thống đưa lên đầu thẻ Chung, thêm lựa chọn **Nằm sẵn dưới khay** khi khởi động cùng Windows.
- Sửa lỗi: Windows tự mở ứng dụng dưới khay thì các việc đang chờ hạn mức không được làm tiếp cho tới khi bạn mở cửa sổ.
<!-- ảnh: team-backup-vi.png | AI dự phòng trong bảng phân công -->

**1.14.0** (29/12/2026)
- Chia nhóm: mọi phần chạy cùng lúc ngay khi bấm **Bắt đầu làm**, chỉ bước ghép và rà soát làm sau cùng. Bỏ mục **Số phần làm cùng lúc** trong Cài đặt.
- AI hết hạn mức thì ứng dụng tự cho làm tiếp khi hạn mức được đặt lại, kể cả sau khi tắt rồi mở lại. Tắt được trong Cài đặt.
- Phần đang làm dở được giữ lại: AI cũ hoặc AI bạn chọn thay đều làm nốt từ đó, không làm lại từ đầu.
- Bản tóm tắt cuối ghi rõ AI nào làm tiếp việc AI nào làm dở.

**1.13.0** (29/12/2026)
- Kéo thả file vào bất kỳ chỗ nào của khung trò chuyện để đính kèm. Nút **Đính kèm** vẫn giữ nguyên.
- Gửi tiếp khi AI đang làm: **Chờ lượt** hoặc **Chuyển hướng**, chọn trong Cài đặt.
- Gợi ý tin nhắn tiếp theo sau mỗi lần chạy.
- Quyền riêng cho từng dự án: **Chỉ sửa file**, **Toàn quyền**, **Toàn quyền và thử sản phẩm**.
- AI tự mở sản phẩm, bấm và gõ để kiểm thử, khi bạn cho phép.
- Ghi số lượt gọi và hạn mức đã tốn sau mỗi lần chạy.
- Nhắc khi một bước chạy lâu hơn hẳn và gợi ý mức nhẹ hơn.
- Chọn góp ý nhỏ của người rà soát để sửa.

**1.12.0** (29/12/2026)
- Chế độ **Chia nhóm**, giai đoạn 4: hoàn thiện việc xử lý sự cố.
- Thêm **Giao cho AI khác** cho phần, bước ghép, rà soát hoặc sửa lỗi đang dở.
- Thêm **Chờ tới ... rồi làm tiếp** khi hết hạn mức.
- Tóm tắt cuối ghi đúng AI đã làm và AI đã sửa, kể cả khi đổi AI giữa chừng.
- Lý do lỗi hiện đầy đủ, không bị cắt cuối dòng.

**1.11.0** (28/12/2026)
- Chế độ **Chia nhóm**, giai đoạn 3: tự kiểm tra, trưởng nhóm ghép, rà soát, trả lỗi về đúng phần, tóm tắt cuối.
- Hỏi trước khi đổi quy ước chung và làm lại phần liên quan.
- Thêm **Ghép phần đã có**, có cảnh báo sản phẩm sẽ thiếu gì.
- Lần chạy Chia nhóm từ bản 1.10.0 mở ra bấm **Ghép và rà soát** được ngay.
- Làm tiếp một lần chạy Chia nhóm thì dòng báo lỗi cũ tự mất.

**1.10.0** (28/12/2026)
- Chế độ **Chia nhóm**, giai đoạn 2: các AI làm song song trong bản sao riêng, chỉ file đúng phạm vi được chép vào dự án.
- Xem tiến độ, dừng hoặc làm lại từng phần. Danh sách file ghi AI nào đã làm.
- Bạn sửa file trong lúc AI làm thì ứng dụng hỏi giữ bản nào, không tự ghi đè.
- Thêm **Số phần làm cùng lúc** trong Cài đặt. Chưa có bước ghép và rà soát.

**1.9.0** (28/12/2026)
- Thêm chế độ **Chia nhóm**, giai đoạn 1: trưởng nhóm đề xuất bảng phân công và quy ước chung, bạn xem, đổi AI, sửa hoặc nhờ chia lại. Chưa chạy các phần.

**1.8.0** (28/12/2026)
- Chọn nền sáng, tối hoặc theo Windows trong **Cài đặt > Giao diện**.

**1.7.0** (28/12/2026)
- Chọn chủ đề màu trong **Cài đặt > Giao diện**: 6 bảng màu pastel, hoặc tự chọn màu chính, màu nút và màu nền.

**1.6.0** (28/12/2026)
- Bộ cài có sẵn ChatGPT (Codex), cài xong chỉ cần đăng nhập. Máy đã có ChatGPT thì bỏ qua.

**1.5.0** (28/12/2026)
- Báo khi công cụ AI cài bằng winget có bản mới, chỉ cập nhật khi bạn bấm.

**1.4.0** (28/12/2026)
- Máy không có winget vẫn cài được công cụ AI: thử bật lại winget, rồi Microsoft Store, rồi tới lệnh cài chính thức của hãng. Luôn hỏi trước khi chạy lệnh của hãng.

**1.3.1** (28/12/2026)
- Bộ cài có ba ô riêng cho Claude, ChatGPT và Antigravity, chỉ tải công cụ bạn chọn.

**1.3.0** (28/12/2026)
- Bộ cài tải và cài luôn các công cụ AI còn thiếu, cài xong chỉ còn đăng nhập.
- Thêm thẻ Sao lưu trong Cài đặt: xem dung lượng từng dự án, chọn bản đưa vào Thùng rác.
- Build từ mã nguồn không còn để lại file `.exe` đòi cài .NET.

**1.2.3** (28/12/2026)
- Thêm nút Cài lại khi công cụ AI bị hỏng hoặc cài dở.
- Máy có nhiều bản của cùng một công cụ thì tự bỏ qua bản hỏng và dùng bản chạy được.

**1.2.2** (28/12/2026)
- Hiện số MB đã tải khi cài công cụ AI, lấy đúng số winget báo.
- Sửa lỗi của 1.2.1: thẻ có thể ghi "Đã tải xong" và khóa nút Hủy khi chưa tải.

**1.2.1** (28/12/2026)
- Thêm nút Hủy khi đang tải công cụ AI, và hỏi lại nếu tắt ứng dụng lúc đang cài.

**1.2.0** (28/12/2026)
- Thêm bộ cài đặt tiếng Việt: lối tắt, nâng cấp đè bản cũ, gỡ cài đặt mà vẫn giữ dữ liệu.

**1.1.0** (28/12/2026)
- Dữ liệu chuyển sang `D:\AppData\S-AI Teamwork\`, đổi được trong Cài đặt.
- Thêm thẻ Giới thiệu.
- Thêm khởi động cùng Windows, thu nhỏ xuống khay hệ thống, đóng cửa sổ nhưng chạy nền.
- Thêm nút Cài tự động cho từng công cụ AI. File `.exe` chạy được trên máy chưa cài .NET.
- Nút Viết code, Tạo ảnh, Rà soát: bấm lần nữa để đóng bảng.

**1.0.0**: bản đầu tiên.

## Tự build

Cần .NET SDK 10, và Inno Setup 6 nếu muốn tạo bộ cài (`winget install --id JRSoftware.InnoSetup -e`). Đóng ứng dụng trước, rồi bấm đúp `Xuat ban.cmd`. Script chạy kiểm thử, tự tăng số phiên bản, xuất file `.exe` vào `publish` và bộ cài vào `bo-cai`. Thư mục này chỉ giữ 2 bộ cài mới nhất, bản cũ hơn được đưa vào Thùng rác. Nội dung bộ cài nằm trong thư mục `cai-dat`. Muốn kèm Codex bản mới hơn thì chạy `cai-dat\Lay Codex.ps1` (tải khoảng 200 MB từ GitHub của OpenAI, có kiểm tra mã SHA-256 và chữ ký số) rồi xuất bản lại. Thư mục `cai-dat\goi-kem` chứa bản đã tải; không có nó thì ChatGPT được tải lúc cài như hai công cụ kia.

Thêm chức năng lớn thì tăng số giữa (1.2 lên 1.3):

```powershell
& '.\Xuat ban.cmd' -Phan minor
```

Mã nguồn dùng tên nội bộ `AITeam`. Kết quả kiểm tra các CLI: [cli-notes.md](cli-notes.md).
