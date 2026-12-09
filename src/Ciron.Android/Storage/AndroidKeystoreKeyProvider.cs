using System.Security.Cryptography;
using Android.Security.Keystore;
using Ciron.Core.Storage;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace Ciron.Android.Storage;

/// <summary>
/// Key of the encrypted database, protected by Android Keystore (RNF-SEG-01). A random 32-byte
/// key is wrapped with an AES-256-GCM key that lives inside the Keystore and cannot be exported;
/// only the wrapped form is written to the app's private files. If the Keystore key is gone (for
/// example after a restore to another phone), the wrapped key is useless and a new one is made:
/// the old database cannot be read by anyone, Ciron included.
/// </summary>
internal sealed class AndroidKeystoreKeyProvider(string directory) : IDatabaseKeyProvider
{
    private const string Store = "AndroidKeyStore";
    private const string Alias = "ciron.database.wrap.v1";
    private const string Transformation = "AES/GCM/NoPadding";
    private const int IvLength = 12;
    private const int TagBits = 128;

    private readonly Lock _gate = new();
    private readonly string _file = Path.Combine(directory, "database.key");

    public byte[] GetOrCreateKey()
    {
        lock (_gate)
        {
            if (TryUnwrap() is { } existing)
            {
                return existing;
            }

            var key = RandomNumberGenerator.GetBytes(32);
            Wrap(key);
            return key;
        }
    }

    public void DeleteKey()
    {
        lock (_gate)
        {
            File.Delete(_file);
            try
            {
                var store = OpenStore();
                if (store.ContainsAlias(Alias))
                {
                    store.DeleteEntry(Alias);
                }
            }
            catch (Java.Lang.Exception)
            {
                // The wrapped key is already gone, which is what makes the old data unreadable.
            }
        }
    }

    private byte[]? TryUnwrap()
    {
        try
        {
            if (!File.Exists(_file) || OpenStore().GetKey(Alias, null) is not { } wrappingKey)
            {
                return null;
            }

            var blob = File.ReadAllBytes(_file);
            if (blob.Length <= IvLength)
            {
                return null;
            }

            var cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(Javax.Crypto.CipherMode.DecryptMode, wrappingKey, new GCMParameterSpec(TagBits, blob, 0, IvLength));
            var key = cipher.DoFinal(blob[IvLength..]);
            return key is { Length: 32 } ? key : null;
        }
        catch (Exception e) when (e is Java.Lang.Exception or IOException or UnauthorizedAccessException)
        {
            return null; // Treated as a lost key: a new one is created.
        }
    }

    private void Wrap(byte[] key)
    {
        var store = OpenStore();
        if (store.ContainsAlias(Alias))
        {
            store.DeleteEntry(Alias);
        }

        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Store)!;
        generator.Init(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
            .SetKeySize(256)!
            .Build());
        var wrappingKey = generator.GenerateKey()!;

        var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(Javax.Crypto.CipherMode.EncryptMode, wrappingKey);
        var iv = cipher.GetIV() ?? throw new InvalidOperationException("The Keystore cipher gave no IV.");
        var wrapped = cipher.DoFinal(key) ?? throw new InvalidOperationException("The Keystore cipher gave no output.");

        Directory.CreateDirectory(directory);
        var temporary = _file + ".tmp";
        File.WriteAllBytes(temporary, [.. iv, .. wrapped]);
        File.Move(temporary, _file, overwrite: true);
    }

    private static KeyStore OpenStore()
    {
        var store = KeyStore.GetInstance(Store)!;
        store.Load(null);
        return store;
    }
}
