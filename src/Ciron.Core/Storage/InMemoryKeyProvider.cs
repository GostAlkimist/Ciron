using System.Security.Cryptography;

namespace Ciron.Core.Storage;

/// <summary>
/// A key that lives only in memory: for tests and tools. Real platforms use the system key store;
/// this one must never back a database that is meant to survive a restart.
/// </summary>
public sealed class InMemoryKeyProvider(byte[]? key = null) : IDatabaseKeyProvider
{
    private byte[]? _key = key;

    public int Created { get; private set; }

    public byte[] GetOrCreateKey()
    {
        if (_key is null)
        {
            _key = RandomNumberGenerator.GetBytes(32);
            Created++;
        }

        return (byte[])_key.Clone();
    }

    public void DeleteKey() => _key = null;
}
