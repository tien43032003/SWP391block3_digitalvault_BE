# Hướng dẫn tích hợp và kiểm thử VNPAY

Tài liệu này hướng dẫn cấu hình VNPAY Sandbox, gọi API tạo thanh toán và kiểm tra kết quả. Backend sử dụng ASP.NET Core/.NET 8; không cần đưa thông tin bí mật VNPAY vào frontend.

## Luồng thanh toán

1. Frontend gọi `POST /api/payments/vnpay` với `userId` và `planId`.
2. Backend kiểm tra user và gói đang hoạt động, lấy giá từ database, rồi tạo subscription và giao dịch `Pending`.
3. Backend trả `paymentUrl`; frontend điều hướng trình duyệt tới URL đó.
4. VNPAY gửi IPN server-to-server tới backend. Chỉ IPN có chữ ký hợp lệ và số tiền khớp mới xác nhận giao dịch và kích hoạt subscription.
5. VNPAY chuyển trình duyệt về Return URL. Return endpoint chỉ xác minh và hiển thị trạng thái; không tự kích hoạt gói.

## Cấu hình VNPAY Sandbox

Bạn cần tài khoản Sandbox và các thông tin merchant do VNPAY cấp:

- `TmnCode`: mã website/terminal.
- `HashSecret`: khóa dùng ký và xác minh chữ ký.
- Public HTTPS URL để VNPAY gọi Return và IPN. Khi chạy local, dùng HTTPS tunnel trỏ tới cổng API.

Đặt các giá trị bằng User Secrets trong thư mục dự án:

```powershell
dotnet user-secrets set "VnPay:TmnCode" "<sandbox-website-code>" --project DigitalVault.API
dotnet user-secrets set "VnPay:HashSecret" "<sandbox-hash-secret>" --project DigitalVault.API
dotnet user-secrets set "VnPay:ReturnUrl" "https://<public-host>/api/payments/vnpay/return" --project DigitalVault.API
```

Trong cấu hình website VNPAY, đặt IPN URL:

```text
https://<public-host>/api/payments/vnpay/ipn
```

Ứng dụng mặc định dùng checkout Sandbox:

```text
https://sandbox.vnpayment.vn/paymentv2/vpcpay.html
```

Không commit `HashSecret`, không đặt khóa này trong frontend, `appsettings.json` hoặc bất kỳ file nào được đưa lên Git. `ReturnUrl` và IPN URL phải truy cập được công khai qua HTTPS.

## Chạy backend

Đảm bảo SQL Server có một user trạng thái `Active` và một subscription plan trạng thái `Active`, giá lớn hơn 0 và thời hạn dương. Cấu hình `ConnectionStrings:DefaultConnection` bằng User Secrets như hướng dẫn trong README gốc, rồi chạy:

```powershell
dotnet run --project DigitalVault.API --launch-profile http
```

Swagger: `http://localhost:5140/swagger`.

## Gọi API tạo thanh toán

Gọi `POST /api/payments/vnpay`:

```json
{
  "userId": 1,
  "planId": 1
}
```

Ví dụ PowerShell:

```powershell
$body = @{
    userId = 1
    planId = 1
} | ConvertTo-Json

$payment = Invoke-RestMethod `
    -Method Post `
    -Uri "http://localhost:5140/api/payments/vnpay" `
    -ContentType "application/json" `
    -Body $body

$payment.paymentUrl
```

Mở URL được trả về để thanh toán bằng dữ liệu thẻ/OTP thử nghiệm do VNPAY Sandbox cung cấp. Không dùng thẻ thật trên môi trường Sandbox.

## Kiểm tra kết quả

- Khi tạo yêu cầu, bản ghi trong `PAYMENT_TRANSACTIONS` và `USER_SUBSCRIPTIONS` ở trạng thái `Pending`.
- Sau IPN thành công và hợp lệ, giao dịch chuyển thành `Success`, subscription chuyển thành `Active`.
- Nếu thanh toán thất bại, giao dịch thành `Failed`, subscription thành `Cancelled`.
- Return có thể được gọi trước IPN; khi đó trạng thái vẫn `Pending`. Hãy kiểm tra lại sau khi IPN được gửi.
- IPN URL cần nhận được callback từ VNPAY; gọi localhost trực tiếp không đủ để kiểm thử callback server-to-server.

## Frontend

Frontend chỉ gọi backend để nhận checkout URL rồi điều hướng:

```javascript
const response = await fetch(`${API_BASE}/api/payments/vnpay`, {
  method: "POST",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ userId, planId })
});

if (!response.ok) {
  throw new Error("Không tạo được giao dịch thanh toán");
}

const payment = await response.json();
window.location.assign(payment.paymentUrl);
```

Frontend không tạo chữ ký VNPAY và không được biết `HashSecret`. Cấu hình `Cors:AllowedOrigins` của backend phải cho phép origin frontend đang chạy.

## Lưu ý bảo mật trước production

Endpoint hiện nhận `userId` trong request body để phục vụ demo vì nhánh hiện tại chưa có cơ chế xác thực người dùng. Không phát hành endpoint này ra production theo cách đó: cần bật xác thực và lấy `userId` từ claim đã xác thực, không tin `userId` do client gửi. Chỉ dùng thông tin Sandbox khi thử nghiệm.
