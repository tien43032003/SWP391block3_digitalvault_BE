using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace DigitalVault.BLL.Security;

public static class PasswordZipArchive
{
    private const uint LocalFileHeaderSignature = 0x04034B50u;
    private const uint CentralDirectoryHeaderSignature = 0x02014B50u;
    private const uint EndOfCentralDirectorySignature = 0x06054B50u;
    private const ushort VersionNeeded = 20;
    private const ushort VersionMadeBy = 20;
    private const ushort GeneralPurposeEncryptedUtf8 = 0x0801;
    private const ushort CompressionMethodDeflate = 8;
    private const int EncryptionHeaderLength = 12;

    private const string PasswordUpper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string PasswordLower = "abcdefghijkmnopqrstuvwxyz";
    private const string PasswordDigits = "23456789";
    private const string PasswordAlphabet = PasswordUpper + PasswordLower + PasswordDigits;

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    public static string GeneratePassword(int length = 16)
    {
        if (length < 3)
            throw new ArgumentOutOfRangeException(nameof(length), "Password length must be at least 3.");

        var chars = new char[length];
        chars[0] = PasswordUpper[RandomNumberGenerator.GetInt32(PasswordUpper.Length)];
        chars[1] = PasswordLower[RandomNumberGenerator.GetInt32(PasswordLower.Length)];
        chars[2] = PasswordDigits[RandomNumberGenerator.GetInt32(PasswordDigits.Length)];

        for (var i = 3; i < length; i++)
            chars[i] = PasswordAlphabet[RandomNumberGenerator.GetInt32(PasswordAlphabet.Length)];

        for (var i = length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string(chars);
    }

    public static string SanitizeEntryFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return "document.bin";

        var segments = fileName.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            return "document.bin";

        var cleaned = StripControlChars(segments[^1]).Trim();
        if (cleaned.Length == 0 || cleaned == "." || cleaned == "..")
            return "document.bin";

        return cleaned;
    }

    public static string BuildZipFileName(string? originalFileName)
    {
        var safeName = SanitizeEntryFileName(originalFileName);
        var folded = FoldToAscii(safeName);
        var lastDot = folded.LastIndexOf('.');
        var rawStem = lastDot > 0
            ? folded[..lastDot]
            : lastDot == 0
                ? string.Empty
                : folded;

        var stemBuilder = new StringBuilder(rawStem.Length);
        foreach (var ch in rawStem)
        {
            var isSafe = (ch >= 'a' && ch <= 'z')
                || (ch >= 'A' && ch <= 'Z')
                || (ch >= '0' && ch <= '9')
                || ch == '-'
                || ch == '_'
                || ch == '.';
            stemBuilder.Append(isSafe ? ch : '_');
        }

        var stem = stemBuilder.ToString().Trim();
        if (stem.Length == 0 || stem.All(c => c == '.'))
            stem = "document";

        const int maxStemLength = 255 - 4; // ".zip"
        if (stem.Length > maxStemLength)
            stem = stem[..maxStemLength];

        return stem + ".zip";
    }

    public static byte[] Create(string entryFileName, byte[] content, string password)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("Password must not be empty.", nameof(password));
        if (content.LongLength > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(content), "Content exceeds maximum ZIP entry size.");

        var sanitizedName = SanitizeEntryFileName(entryFileName);
        var nameBytes = Encoding.UTF8.GetBytes(sanitizedName);
        if (nameBytes.Length > ushort.MaxValue)
            throw new ArgumentException("Entry file name exceeds maximum ZIP header length.", nameof(entryFileName));

        var crc32 = ComputeCrc32(content);
        byte[] compressedPayload;
        using (var deflateStreamBuffer = new MemoryStream())
        {
            using (var deflate = new DeflateStream(deflateStreamBuffer, CompressionLevel.Optimal, leaveOpen: true))
                deflate.Write(content, 0, content.Length);
            compressedPayload = deflateStreamBuffer.ToArray();
        }

        var totalCompressedLength = (long)EncryptionHeaderLength + compressedPayload.Length;
        if (totalCompressedLength > uint.MaxValue)
            throw new InvalidOperationException("Compressed payload exceeds maximum ZIP32 size.");

        var passwordBytes = Encoding.UTF8.GetBytes(password);
        var cipher = new ZipCryptoCipher(passwordBytes);

        var headerPlain = new byte[EncryptionHeaderLength];
        RandomNumberGenerator.Fill(headerPlain.AsSpan(0, EncryptionHeaderLength - 1));
        headerPlain[EncryptionHeaderLength - 1] = (byte)((crc32 >> 24) & 0xFF);

        var encryptedPayload = new byte[EncryptionHeaderLength + compressedPayload.Length];
        for (var i = 0; i < EncryptionHeaderLength; i++)
            encryptedPayload[i] = cipher.EncryptByte(headerPlain[i]);
        for (var i = 0; i < compressedPayload.Length; i++)
            encryptedPayload[EncryptionHeaderLength + i] = cipher.EncryptByte(compressedPayload[i]);

        var (dosTime, dosDate) = GetDosTimestamp(DateTime.UtcNow);
        var compressedSize = (uint)totalCompressedLength;
        var uncompressedSize = (uint)content.Length;

        var localHeaderLength = 30L + nameBytes.Length;
        var centralDirectoryOffsetLong = localHeaderLength + encryptedPayload.Length;
        var centralDirectorySizeLong = 46L + nameBytes.Length;
        if (centralDirectoryOffsetLong > uint.MaxValue || centralDirectorySizeLong > uint.MaxValue)
            throw new InvalidOperationException("Archive offsets exceed ZIP32 limits.");

        var centralDirectoryOffset = (uint)centralDirectoryOffsetLong;
        var centralDirectorySize = (uint)centralDirectorySizeLong;

        using var archiveStream = new MemoryStream((int)(centralDirectoryOffsetLong + centralDirectorySizeLong + 22));
        using var writer = new BinaryWriter(archiveStream, Encoding.UTF8, leaveOpen: true);

        // Local File Header
        writer.Write(LocalFileHeaderSignature);
        writer.Write(VersionNeeded);
        writer.Write(GeneralPurposeEncryptedUtf8);
        writer.Write(CompressionMethodDeflate);
        writer.Write(dosTime);
        writer.Write(dosDate);
        writer.Write(crc32);
        writer.Write(compressedSize);
        writer.Write(uncompressedSize);
        writer.Write((ushort)nameBytes.Length);
        writer.Write((ushort)0); // Extra field length
        writer.Write(nameBytes);

        // Encrypted header + Deflate stream
        writer.Write(encryptedPayload);

        // Central Directory File Header
        writer.Write(CentralDirectoryHeaderSignature);
        writer.Write(VersionMadeBy);
        writer.Write(VersionNeeded);
        writer.Write(GeneralPurposeEncryptedUtf8);
        writer.Write(CompressionMethodDeflate);
        writer.Write(dosTime);
        writer.Write(dosDate);
        writer.Write(crc32);
        writer.Write(compressedSize);
        writer.Write(uncompressedSize);
        writer.Write((ushort)nameBytes.Length);
        writer.Write((ushort)0); // Extra field length
        writer.Write((ushort)0); // File comment length
        writer.Write((ushort)0); // Disk number start
        writer.Write((ushort)0); // Internal file attributes
        writer.Write(0u);        // External file attributes
        writer.Write(0u);        // Relative offset of local header
        writer.Write(nameBytes);

        // End of Central Directory Record
        writer.Write(EndOfCentralDirectorySignature);
        writer.Write((ushort)0); // Number of this disk
        writer.Write((ushort)0); // Disk where central directory starts
        writer.Write((ushort)1); // Entries on this disk
        writer.Write((ushort)1); // Total entries
        writer.Write(centralDirectorySize);
        writer.Write(centralDirectoryOffset);
        writer.Write((ushort)0); // Comment length

        writer.Flush();
        return archiveStream.ToArray();
    }

    public static byte[] ExtractSingle(byte[] zipBytes, string password)
    {
        ArgumentNullException.ThrowIfNull(zipBytes);
        if (string.IsNullOrEmpty(password))
            throw new InvalidDataException("Password is required.");
        if (zipBytes.Length < 22)
            throw new InvalidDataException("ZIP archive is truncated.");

        var eocdOffset = FindEndOfCentralDirectory(zipBytes);
        var span = zipBytes.AsSpan();

        var diskNumber = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(eocdOffset + 4, 2));
        var cdDisk = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(eocdOffset + 6, 2));
        var entriesOnDisk = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(eocdOffset + 8, 2));
        var totalEntries = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(eocdOffset + 10, 2));
        var cdSize = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(eocdOffset + 12, 4));
        var cdOffset = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(eocdOffset + 16, 4));
        var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(eocdOffset + 20, 2));

        if (diskNumber != 0 || cdDisk != 0 || entriesOnDisk != 1 || totalEntries != 1)
            throw new InvalidDataException("ZIP archive must contain exactly one entry.");
        if (eocdOffset + 22 + commentLength != zipBytes.Length)
            throw new InvalidDataException("ZIP end of central directory length is invalid.");
        if ((long)cdOffset + cdSize > eocdOffset || cdSize < 46)
            throw new InvalidDataException("ZIP central directory bounds are invalid.");

        var cd = span.Slice((int)cdOffset, (int)cdSize);
        if (BinaryPrimitives.ReadUInt32LittleEndian(cd.Slice(0, 4)) != CentralDirectoryHeaderSignature)
            throw new InvalidDataException("Invalid ZIP central directory signature.");

        var cdFlags = BinaryPrimitives.ReadUInt16LittleEndian(cd.Slice(8, 2));
        var cdMethod = BinaryPrimitives.ReadUInt16LittleEndian(cd.Slice(10, 2));
        var cdModTime = BinaryPrimitives.ReadUInt16LittleEndian(cd.Slice(12, 2));
        var crc32 = BinaryPrimitives.ReadUInt32LittleEndian(cd.Slice(16, 4));
        var compressedSize = BinaryPrimitives.ReadUInt32LittleEndian(cd.Slice(20, 4));
        var uncompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(cd.Slice(24, 4));
        var cdNameLength = BinaryPrimitives.ReadUInt16LittleEndian(cd.Slice(28, 2));
        var cdExtraLength = BinaryPrimitives.ReadUInt16LittleEndian(cd.Slice(30, 2));
        var cdCommentLength = BinaryPrimitives.ReadUInt16LittleEndian(cd.Slice(32, 2));
        var localHeaderOffset = BinaryPrimitives.ReadUInt32LittleEndian(cd.Slice(42, 4));

        if (46 + cdNameLength + cdExtraLength + cdCommentLength != cdSize)
            throw new InvalidDataException("ZIP central directory entry is corrupt.");
        if ((cdFlags & 0x0001) == 0)
            throw new InvalidDataException("ZIP entry is not encrypted.");
        if (cdMethod != CompressionMethodDeflate)
            throw new InvalidDataException("Unsupported ZIP compression method.");
        if ((long)localHeaderOffset + 30 > cdOffset)
            throw new InvalidDataException("ZIP local header offset is invalid.");

        var lfh = span.Slice((int)localHeaderOffset);
        if (BinaryPrimitives.ReadUInt32LittleEndian(lfh.Slice(0, 4)) != LocalFileHeaderSignature)
            throw new InvalidDataException("Invalid ZIP local file header signature.");

        var lfhFlags = BinaryPrimitives.ReadUInt16LittleEndian(lfh.Slice(6, 2));
        var lfhMethod = BinaryPrimitives.ReadUInt16LittleEndian(lfh.Slice(8, 2));
        var lfhNameLength = BinaryPrimitives.ReadUInt16LittleEndian(lfh.Slice(26, 2));
        var lfhExtraLength = BinaryPrimitives.ReadUInt16LittleEndian(lfh.Slice(28, 2));
        if (lfhMethod != cdMethod)
            throw new InvalidDataException("ZIP header compression method mismatch.");

        var dataOffsetLong = (long)localHeaderOffset + 30 + lfhNameLength + lfhExtraLength;
        if (dataOffsetLong + compressedSize > cdOffset)
            throw new InvalidDataException("ZIP entry payload exceeds central directory offset.");
        if (compressedSize < EncryptionHeaderLength)
            throw new InvalidDataException("ZIP encrypted entry payload is truncated.");
        if (uncompressedSize > int.MaxValue)
            throw new InvalidDataException("ZIP entry exceeds supported uncompressed size.");

        var encryptedPayload = span.Slice((int)dataOffsetLong, (int)compressedSize);
        var cipher = new ZipCryptoCipher(Encoding.UTF8.GetBytes(password));

        var decryptedHeader = new byte[EncryptionHeaderLength];
        for (var i = 0; i < EncryptionHeaderLength; i++)
            decryptedHeader[i] = cipher.DecryptByteFromStream(encryptedPayload[i]);

        var expectedCheckByte = (lfhFlags & 0x0008) != 0
            ? (byte)((cdModTime >> 8) & 0xFF)
            : (byte)((crc32 >> 24) & 0xFF);
        if (decryptedHeader[EncryptionHeaderLength - 1] != expectedCheckByte)
            throw new InvalidDataException("Invalid password or corrupt ZIP encryption header.");

        var encryptedDeflate = encryptedPayload.Slice(EncryptionHeaderLength);
        var decryptedDeflate = new byte[encryptedDeflate.Length];
        for (var i = 0; i < encryptedDeflate.Length; i++)
            decryptedDeflate[i] = cipher.DecryptByteFromStream(encryptedDeflate[i]);

        byte[] decompressed;
        try
        {
            using var input = new MemoryStream(decryptedDeflate, writable: false);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream(uncompressedSize <= int.MaxValue ? (int)Math.Min(uncompressedSize, 1024 * 1024) : 1024);

            var buffer = new byte[8192];
            long totalRead = 0;
            int read;
            while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
            {
                totalRead += read;
                if (totalRead > uncompressedSize)
                    throw new InvalidDataException("Decompressed size exceeds declared ZIP entry size.");
                output.Write(buffer, 0, read);
            }

            if (totalRead != uncompressedSize)
                throw new InvalidDataException("Decompressed size does not match declared ZIP entry size.");

            decompressed = output.ToArray();
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("Failed to decompress ZIP entry with the provided password.", ex);
        }

        var actualCrc = ComputeCrc32(decompressed);
        if (actualCrc != crc32)
            throw new InvalidDataException("CRC-32 mismatch; password may be incorrect or archive is corrupt.");

        return decompressed;
    }

    private static int FindEndOfCentralDirectory(byte[] zipBytes)
    {
        var minOffset = Math.Max(0, zipBytes.Length - 22 - ushort.MaxValue);
        for (var offset = zipBytes.Length - 22; offset >= minOffset; offset--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(zipBytes.AsSpan(offset, 4)) == EndOfCentralDirectorySignature)
            {
                var commentLen = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(offset + 20, 2));
                if (offset + 22 + commentLen == zipBytes.Length)
                    return offset;
            }
        }

        throw new InvalidDataException("ZIP end of central directory record not found.");
    }

    private static (ushort DosTime, ushort DosDate) GetDosTimestamp(DateTime utcNow)
    {
        var year = Math.Clamp(utcNow.Year, 1980, 2107);
        var month = Math.Clamp(utcNow.Month, 1, 12);
        var day = Math.Clamp(utcNow.Day, 1, DateTime.DaysInMonth(year, month));
        var hour = Math.Clamp(utcNow.Hour, 0, 23);
        var minute = Math.Clamp(utcNow.Minute, 0, 59);
        var second = Math.Clamp(utcNow.Second / 2, 0, 29);

        var dosTime = (ushort)((hour << 11) | (minute << 5) | second);
        var dosDate = (ushort)(((year - 1980) << 9) | (month << 5) | day);
        return (dosTime, dosDate);
    }

    private static string StripControlChars(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (ch != '\0' && !char.IsControl(ch))
                sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string FoldToAscii(string value)
    {
        var replaced = value.Replace('đ', 'd').Replace('Đ', 'D');
        var decomposed = replaced.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(FoldVietnameseChar(ch));
        }
        return sb.ToString();
    }

    private static char FoldVietnameseChar(char ch) => ch switch
    {
        'à' or 'á' or 'ạ' or 'ả' or 'ã' or 'â' or 'ầ' or 'ấ' or 'ậ' or 'ẩ' or 'ẫ' or 'ă' or 'ằ' or 'ắ' or 'ặ' or 'ẳ' or 'ẵ' => 'a',
        'À' or 'Á' or 'Ạ' or 'Ả' or 'Ã' or 'Â' or 'Ầ' or 'Ấ' or 'Ậ' or 'Ẩ' or 'Ẫ' or 'Ă' or 'Ằ' or 'Ắ' or 'Ặ' or 'Ẳ' or 'Ẵ' => 'A',
        'è' or 'é' or 'ẹ' or 'ẻ' or 'ẽ' or 'ê' or 'ề' or 'ế' or 'ệ' or 'ể' or 'ễ' => 'e',
        'È' or 'É' or 'Ẹ' or 'Ẻ' or 'Ẽ' or 'Ê' or 'Ề' or 'Ế' or 'Ệ' or 'Ể' or 'Ễ' => 'E',
        'ì' or 'í' or 'ị' or 'ỉ' or 'ĩ' => 'i',
        'Ì' or 'Í' or 'Ị' or 'Ỉ' or 'Ĩ' => 'I',
        'ò' or 'ó' or 'ọ' or 'ỏ' or 'õ' or 'ô' or 'ồ' or 'ố' or 'ộ' or 'ổ' or 'ỗ' or 'ơ' or 'ờ' or 'ớ' or 'ợ' or 'ở' or 'ỡ' => 'o',
        'Ò' or 'Ó' or 'Ọ' or 'Ỏ' or 'Õ' or 'Ô' or 'Ồ' or 'Ố' or 'Ộ' or 'Ổ' or 'Ỗ' or 'Ơ' or 'Ờ' or 'Ớ' or 'Ợ' or 'Ở' or 'Ỡ' => 'O',
        'ù' or 'ú' or 'ụ' or 'ủ' or 'ũ' or 'ư' or 'ừ' or 'ứ' or 'ự' or 'ử' or 'ữ' => 'u',
        'Ù' or 'Ú' or 'Ụ' or 'Ủ' or 'Ũ' or 'Ư' or 'Ừ' or 'Ứ' or 'Ự' or 'Ử' or 'Ữ' => 'U',
        'ỳ' or 'ý' or 'ỵ' or 'ỷ' or 'ỹ' => 'y',
        'Ỳ' or 'Ý' or 'Ỵ' or 'Ỷ' or 'Ỹ' => 'Y',
        _ => ch
    };

    private static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
            crc = (crc >> 8) ^ Crc32Table[(crc ^ b) & 0xFFu];
        return ~crc;
    }

    private static uint Crc32Byte(uint crc, byte b)
        => (crc >> 8) ^ Crc32Table[(crc ^ b) & 0xFFu];

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
                c = (c & 1u) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            table[i] = c;
        }
        return table;
    }

    private struct ZipCryptoCipher
    {
        private uint _key0;
        private uint _key1;
        private uint _key2;

        public ZipCryptoCipher(ReadOnlySpan<byte> passwordBytes)
        {
            _key0 = 0x12345678u;
            _key1 = 0x23456789u;
            _key2 = 0x34567890u;

            foreach (var b in passwordBytes)
                UpdateKeys(b);
        }

        public byte EncryptByte(byte plain)
        {
            var cipher = (byte)(plain ^ DecryptByte());
            UpdateKeys(plain);
            return cipher;
        }

        public byte DecryptByteFromStream(byte cipher)
        {
            var plain = (byte)(cipher ^ DecryptByte());
            UpdateKeys(plain);
            return plain;
        }

        private byte DecryptByte()
        {
            var temp = (_key2 & 0xFFFFu) | 2u;
            return (byte)(((temp * (temp ^ 1u)) >> 8) & 0xFFu);
        }

        private void UpdateKeys(byte b)
        {
            _key0 = Crc32Byte(_key0, b);
            _key1 += _key0 & 0xFFu;
            _key1 = _key1 * 134775813u + 1u;
            _key2 = Crc32Byte(_key2, (byte)(_key1 >> 24));
        }
    }
}
