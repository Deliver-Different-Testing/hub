using System.Security.Cryptography;

namespace Hub.Shared;

/// <summary>AES encryption of the sensitive claims (tenant connection string etc.) inside a Hub-issued token. The IV is prepended to the ciphertext.</summary>
public static class ClaimsCipher
{
    public static string Encrypt(string claims, string key)
    {
        using var aesAlg = Aes.Create();
        var keyBytes = Convert.FromBase64String(key);
        aesAlg.Key = keyBytes;
        // Generate a cryptographically secure random IV
        aesAlg.GenerateIV();
        var iv = aesAlg.IV;

        using var encryptor = aesAlg.CreateEncryptor(aesAlg.Key, aesAlg.IV);
        using var msEncrypt = new MemoryStream();
        // Write the IV to the beginning of the stream
        msEncrypt.Write(iv, 0, iv.Length);
        using (var csEncrypt = new CryptoStream(msEncrypt, encryptor, CryptoStreamMode.Write))
        using (var swEncrypt = new StreamWriter(csEncrypt))
            swEncrypt.Write(claims);

        return Convert.ToBase64String(msEncrypt.ToArray());
    }

    public static string Decrypt(string encryptedClaims, string key)
    {
        var fullCipherText = Convert.FromBase64String(encryptedClaims);
        using var aesAlg = Aes.Create();
        var keyBytes = Convert.FromBase64String(key);
        aesAlg.Key = keyBytes;

        // The IV was written at the beginning of the ciphertext during encryption.
        var ivLength = aesAlg.BlockSize / 8;
        if (fullCipherText.Length < ivLength)
        {
            throw new ArgumentException("Encrypted payload too short to contain an IV.", nameof(encryptedClaims));
        }

        var iv = new byte[ivLength];
        Array.Copy(fullCipherText, 0, iv, 0, ivLength);
        aesAlg.IV = iv;

        var cipherTextWithoutIv = new byte[fullCipherText.Length - ivLength];
        Array.Copy(fullCipherText, ivLength, cipherTextWithoutIv, 0, cipherTextWithoutIv.Length);

        using var decryptor = aesAlg.CreateDecryptor(aesAlg.Key, aesAlg.IV);
        using var msDecrypt = new MemoryStream(cipherTextWithoutIv);
        using var csDecrypt = new CryptoStream(msDecrypt, decryptor, CryptoStreamMode.Read);
        using var srDecrypt = new StreamReader(csDecrypt);
        return srDecrypt.ReadToEnd();
    }
}
