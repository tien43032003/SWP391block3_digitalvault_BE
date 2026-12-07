namespace DigitalVault.DAL.Entities;

// Nội dung tài liệu đã mã hoá (AES-GCM) được lưu trong PostgreSQL thay vì ổ đĩa, vì ổ đĩa của Render bị xoá khi khởi động lại.
// DocumentId là mã 32 ký tự hex mà IDocumentStore trả về và các bảng ASSET_DOCUMENTS, HANDOVER_DOCUMENTS tham chiếu tới
public partial class StoredDocument
{
    public string DocumentId { get; set; } = null!;

    public byte[] Content { get; set; } = null!;

    public DateTime CreatedAt { get; set; }
}
