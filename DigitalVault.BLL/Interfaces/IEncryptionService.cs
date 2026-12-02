namespace DigitalVault.BLL.Interfaces;

public interface IEncryptionService
{
    string GenerateWrappedKey();
    byte[] Encrypt(byte[] plaintext, string wrappedKeyBase64, int keyId);
    int ExtractKeyId(byte[] encryptedPayload);
    byte[] Decrypt(byte[] encryptedPayload, string wrappedKeyBase64);
}
