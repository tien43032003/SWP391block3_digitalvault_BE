namespace DigitalVault.BLL.DTOs;

public class UploadAssetDocumentCommand
{
    public int AssetId { get; set; }
    public string FileName { get; set; } = null!;
    public string ContentType { get; set; } = "application/octet-stream";
    public long FileSize { get; set; }
    public Stream ContentStream { get; set; } = null!;
}

public class AssetDocumentDto
{
    public int DocumentId { get; set; }
    public int AssetId { get; set; }
    public string FileName { get; set; } = null!;
    public string FileType { get; set; } = null!;
    public long FileSizeBytes { get; set; }
    public bool IsEncrypted { get; set; }
    public int UploadedBy { get; set; }
    public string UploadedByName { get; set; } = null!;
    public string Status { get; set; } = null!;
    public DateTime UploadedAt { get; set; }
}

public class DownloadedDocumentDto
{
    public string FileName { get; set; } = null!;
    public string ContentType { get; set; } = "application/octet-stream";
    public byte[] Content { get; set; } = [];
}
