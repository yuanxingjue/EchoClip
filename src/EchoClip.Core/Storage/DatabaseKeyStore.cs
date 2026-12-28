using System.Security.Cryptography;

namespace EchoClip.Core.Storage;

/// <summary>
/// Generates a random 256-bit database key and protects it with Windows DPAPI
/// in the current user's scope. The protected key is only useful to that Windows user.
/// </summary>
public sealed class DatabaseKeyStore
{
    private const int KeySizeBytes = 32;

    public DatabaseKeyStore(string keyFilePath)
    {
        KeyFilePath = Path.GetFullPath(keyFilePath);
    }

    public string KeyFilePath { get; }

    public byte[] GetOrCreateKey()
    {
        if (File.Exists(KeyFilePath))
        {
            return ReadKey();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(KeyFilePath)
            ?? throw new InvalidOperationException("无法确定密钥文件目录。"));

        var key = RandomNumberGenerator.GetBytes(KeySizeBytes);
        var protectedKey = ProtectedData.Protect(key, optionalEntropy: null, DataProtectionScope.CurrentUser);
        var encoded = Convert.ToBase64String(protectedKey);
        var tempPath = KeyFilePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tempPath, encoded, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, KeyFilePath, overwrite: false);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup only.
            }
        }

        return key;
    }

    private byte[] ReadKey()
    {
        byte[] protectedBytes;
        try
        {
            var encoded = File.ReadAllText(KeyFilePath).Trim();
            protectedBytes = Convert.FromBase64String(encoded);
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException("数据库密钥文件损坏或无法读取。", ex);
        }

        byte[] key;
        try
        {
            key = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException ex)
        {
            throw new InvalidDataException("无法使用当前 Windows 用户解密数据库密钥。", ex);
        }

        if (key.Length != KeySizeBytes)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new InvalidDataException("数据库密钥长度无效。");
        }

        return key;
    }
}
