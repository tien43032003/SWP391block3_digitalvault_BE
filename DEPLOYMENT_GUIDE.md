# Hướng dẫn Triển khai Hệ thống Khóa Ký Riêng

## 📋 Tổng quan

Hệ thống khóa ký riêng cho phép mỗi người dùng có cặp khóa RSA riêng:
- **Khóa bí mật**: Người dùng giữ trong trình duyệt/tệp tải về
- **Khóa công khai**: Gửi lên server và lưu vào database
- **Chữ ký số**: FE tự ký tài liệu rồi gửi kèm chữ ký

## 🚀 Thứ tự Triển khai

### Bước 1: Cập nhật Database
```sql
-- Chạy script tạo bảng khóa ký
\database\04-them-bang-khoa-ky.sql
```

### Bước 2: Deploy Backend
1. **Build solution:**
   ```bash
   dotnet build DigitalVault.sln
   ```

2. **Cấu hình `appsettings.json`:**
   ```json
   "Security": {
     "RequireSignature": false,  // GIỮ false cho đến khi FE hoàn thành
     "SignerCertificates": []    // Các certificate cấu hình sẵn (tùy chọn)
   }
   ```

3. **Deploy các thành phần:**
   - API endpoints mới
   - Services xử lý chữ ký
   - DocumentProtection logic

### Bước 3: Thông báo FE
Thông báo FE về các API mới:
- `GET /api/signing-keys/current` - Lấy khóa hiện tại
- `POST /api/signing-keys` - Đăng ký khóa mới
- `POST /api/documents/upload` - Upload tài liệu có chữ ký
- `GET /api/documents/{id}/verify` - Kiểm tra chữ ký

### Bước 4: FE Phát triển
FE cần:
1. Tạo cặp khóa RSA trong trình duyệt
2. Lưu private key (mã hóa bằng mật khẩu)
3. Gửi public key lên BE
4. Ký tài liệu trước khi upload

### Bước 5: Test Integration
1. **Test không chữ ký** (Security:RequireSignature = false):
   - Upload document không ký → phải thành công

2. **Test với chữ ký** (Security:RequireSignature = true):
   - Tạo khóa → Upload document có ký → phải thành công
   - Upload document không ký → phải báo lỗi
   - Upload với chữ ký sai → phải báo lỗi

### Bước 6: Bật RequireSignature
Khi FE đã hoàn thành và test xong:
```json
"Security": {
  "RequireSignature": true  // BẬT chế độ yêu cầu chữ ký
}
```

## 🔧 API Chi tiết

### 1. Đăng ký Khóa
```http
POST /api/signing-keys
Content-Type: application/json

{
  "publicKeyPem": "-----BEGIN PUBLIC KEY-----\n...\n-----END PUBLIC KEY-----"
}
```

**Quy tắc:**
- Khóa phải là RSA, 2048-4096 bit
- Không chấp nhận private key
- Đăng ký khóa mới → khóa cũ bị Revoked

### 2. Upload Tài liệu
```http
POST /api/documents/upload
Content-Type: application/json

{
  "content": "base64-encoded-content",
  "signature": "base64-encoded-signature"  // tùy chọn khi RequireSignature=false
}
```

**Quy tắc khi RequireSignature=true:**
- Người có khóa riêng: CHỈ chấp nhận chữ ký từ khóa của họ
- Người không có khóa: từ chối (phải tạo khóa trước)

## 🧪 Testing

### Unit Tests
```bash
# Chạy tests với invariant culture (tránh lỗi localization)
$env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT = "1"
dotnet test DigitalVault.Tests
```

### Test Cases
1. **Đăng ký khóa hợp lệ** → thành công
2. **Đăng ký private key** → lỗi 400
3. **Đăng ký khóa 1024-bit** → lỗi 400  
4. **Đăng ký lần 2** → khóa cũ revoked
5. **Upload có chữ ký đúng** → thành công
6. **Upload có chữ ký sai** → lỗi 400
7. **Upload không chữ ký** (RequireSignature=true) → lỗi 400

## ⚠️ Lưu ý Quan trọng

### 1. Về Security:RequireSignature
- **LUÔN giữ = false** trong giai đoạn FE đang phát triển
- **CHỈ bật = true** khi FE đã hoàn thành và test xong
- Nếu bật sớm: toàn bộ upload sẽ fail

### 2. Về Database
- Script tạo bảng có trigger audit log
- Mỗi user chỉ 1 khóa Active tại một thời điểm
- Khóa revoked vẫn lưu lại để verify tài liệu cũ

### 3. Về Performance
- Chữ ký RSA 2048-bit: ~256 bytes
- Verification nhanh (vài ms)
- Có cache certificate để tăng performance

### 4. Về Error Messages
Tất cả lỗi trả về tiếng Việt:
- "Khóa công khai không hợp lệ"
- "Bạn đã có khóa ký riêng. Chỉ chữ ký từ khóa của bạn mới được chấp nhận."
- "Bạn chưa tạo khóa ký riêng. Vui lòng tạo khóa trước khi ký tài liệu."

## 🔄 Rollback Plan

Nếu có vấn đề:
1. **Đặt RequireSignature = false** → cho phép upload không ký
2. **Disable SigningKeyController** tạm thời nếu cần
3. Database changes là additive, không ảnh hưởng tính năng cũ

## Vấn Đề

Khi gặp vấn đề:
1. Kiểm tra logs (Serilog)
2. Verify database connection
3. Test với Postman/curl trước
4. Contact dev team nếu cần