using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Ogive.Core.Privacy;

/// <summary>A file locked with a password, for bundles and backups made by hand. Only the
/// platform's own cryptography is used, nothing written here: the key comes from the password through PBKDF2 with
/// SHA-256 (<see cref="Rfc2898DeriveBytes.Pbkdf2(byte[], byte[], int, HashAlgorithmName, int)"/>, a random 16-byte salt and
/// <see cref="Iterations"/> rounds, so each guess is slow), and the file is sealed with AES-256 in GCM mode
/// (<see cref="AesGcm"/>, a random 12-byte nonce and a 16-byte tag), which also proves on opening that not one byte was
/// changed. The header (everything before the sealed bytes) is bound in as associated data, so it cannot be edited
/// either.
/// <para>Layout: "OGIVELK1" (8 bytes) · format 1 (1 byte) · rounds (4 bytes, big-endian) · salt (16) · nonce (12) ·
/// tag (16) · the sealed bytes.</para>
/// <para>There is no way back in without the password: it is not kept anywhere, nor any hint of it. A lost password
/// means a lost file. A wrong password and a changed or cut-off file give the same answer: the tag does not match.</para></summary>
public static class LockedFile
{
    public static readonly byte[] Magic = "OGIVELK1"u8.ToArray();
    public const byte Format = 1;
    /// <summary>PBKDF2-SHA256 rounds for a new file (OWASP's 2023 figure for this hash).</summary>
    public const int Iterations = 600_000;
    /// <summary>Rounds a file may ask for: fewer would make guessing cheap, more would let a planted file stall the opening.</summary>
    public const int MinIterations = 100_000, MaxIterations = 5_000_000;
    public const int SaltBytes = 16, NonceBytes = 12, TagBytes = 16, KeyBytes = 32;
    public const int HeaderBytes = 8 + 1 + 4 + SaltBytes + NonceBytes;
    /// <summary>The shortest password taken for a new file.</summary>
    public const int MinPassword = 8;

    /// <summary>Problem keys (language keys).</summary>
    public const string WrongOrDamaged = "Privacy.Lock.Wrong", NotLocked = "Privacy.Lock.Damaged", NoAes = "Privacy.Lock.NoAes",
        Needed = "Privacy.Lock.Needed";

    /// <summary>Whether the platform has AES-GCM (every desktop Ogive runs on does; checked so the answer is calm if not).</summary>
    public static bool Supported => AesGcm.IsSupported;

    /// <summary>Whether the bytes start as a locked file does.</summary>
    public static bool IsLocked(ReadOnlySpan<byte> data) => data.Length >= Magic.Length && data[..Magic.Length].SequenceEqual(Magic);

    /// <summary>Whether the file at <paramref name="path"/> is a locked file (its first bytes); false when it cannot be read.</summary>
    public static bool IsLocked(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[8];
            return f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length && IsLocked(head);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>Seals <paramref name="plain"/> with <paramref name="password"/>.</summary>
    public static byte[] Lock(byte[] plain, string password) => Lock(plain, password, Iterations);

    internal static byte[] Lock(byte[] plain, string password, int iterations)
    {
        ArgumentNullException.ThrowIfNull(plain);
        if (string.IsNullOrEmpty(password)) throw new ArgumentException("no password", nameof(password));
        var output = new byte[HeaderBytes + TagBytes + plain.Length];
        Magic.CopyTo(output, 0);
        output[8] = Format;
        BinaryPrimitives.WriteInt32BigEndian(output.AsSpan(9), iterations);
        RandomNumberGenerator.Fill(output.AsSpan(13, SaltBytes));
        RandomNumberGenerator.Fill(output.AsSpan(13 + SaltBytes, NonceBytes));
        var key = Key(password, output.AsSpan(13, SaltBytes).ToArray(), iterations);
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Encrypt(output.AsSpan(13 + SaltBytes, NonceBytes), plain, output.AsSpan(HeaderBytes + TagBytes),
                output.AsSpan(HeaderBytes, TagBytes), output.AsSpan(0, HeaderBytes));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
        return output;
    }

    /// <summary>Seals in place, for a large profile: <paramref name="buffer"/> holds the plain bytes from
    /// <see cref="HeaderBytes"/> + <see cref="TagBytes"/> on (the first bytes are free); afterwards it is the locked file,
    /// the same layout and bytes as <see cref="Lock(byte[], string, int)"/> would give, with no second copy made.</summary>
    internal static void LockInPlace(byte[] buffer, string password, int iterations)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (buffer.Length < HeaderBytes + TagBytes) throw new ArgumentException("too short", nameof(buffer));
        if (string.IsNullOrEmpty(password)) throw new ArgumentException("no password", nameof(password));
        Magic.CopyTo(buffer, 0);
        buffer[8] = Format;
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(9), iterations);
        RandomNumberGenerator.Fill(buffer.AsSpan(13, SaltBytes));
        RandomNumberGenerator.Fill(buffer.AsSpan(13 + SaltBytes, NonceBytes));
        var key = Key(password, buffer.AsSpan(13, SaltBytes).ToArray(), iterations);
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            var body = buffer.AsSpan(HeaderBytes + TagBytes);
            aes.Encrypt(buffer.AsSpan(13 + SaltBytes, NonceBytes), body, body, buffer.AsSpan(HeaderBytes, TagBytes), buffer.AsSpan(0, HeaderBytes));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    /// <summary>Opens a locked file in place: true with the plain bytes in <paramref name="data"/> from
    /// <see cref="HeaderBytes"/> + <see cref="TagBytes"/> on; false with <paramref name="problem"/> as <see cref="Unlock"/>
    /// gives it (the sealed bytes are then cleared).</summary>
    internal static bool UnlockInPlace(byte[] data, string password, out string problem)
    {
        problem = NotLocked;
        if (data == null || data.Length < HeaderBytes + TagBytes || !IsLocked(data) || data[8] != Format) return false;
        int iterations = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(9));
        if (iterations < MinIterations || iterations > MaxIterations) return false;
        problem = WrongOrDamaged;
        if (string.IsNullOrEmpty(password)) return false;
        if (!Supported) { problem = NoAes; return false; }
        var key = Key(password, data.AsSpan(13, SaltBytes).ToArray(), iterations);
        var body = data.AsSpan(HeaderBytes + TagBytes);
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(data.AsSpan(13 + SaltBytes, NonceBytes), body, data.AsSpan(HeaderBytes, TagBytes), body, data.AsSpan(0, HeaderBytes));
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(body);
            return false;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
        problem = "";
        return true;
    }

    /// <summary>The bytes sealed in a locked file; null with <paramref name="problem"/> a language key when it is not one,
    /// the platform has no AES-GCM, or the password is wrong or the file was changed or cut short (one answer for both:
    /// the tag tells them apart from a good file, not from each other).</summary>
    public static byte[]? Unlock(byte[] data, string password, out string problem)
    {
        problem = NotLocked;
        if (data == null || data.Length < HeaderBytes + TagBytes || !IsLocked(data) || data[8] != Format) return null;
        int iterations = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(9));
        if (iterations < MinIterations || iterations > MaxIterations) return null;
        problem = WrongOrDamaged;
        if (string.IsNullOrEmpty(password)) return null;
        if (!Supported) { problem = NoAes; return null; }
        var key = Key(password, data.AsSpan(13, SaltBytes).ToArray(), iterations);
        var plain = new byte[data.Length - HeaderBytes - TagBytes];
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(data.AsSpan(13 + SaltBytes, NonceBytes), data.AsSpan(HeaderBytes + TagBytes), data.AsSpan(HeaderBytes, TagBytes),
                plain, data.AsSpan(0, HeaderBytes));
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(plain);
            return null;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
        problem = "";
        return plain;
    }

    /// <summary>For a reader of a file that may be locked: true to go on with <paramref name="data"/> (a plain file as it
    /// is, a locked one opened with <paramref name="password"/>); false with <paramref name="problem"/> when it is locked
    /// and no password was given (<see cref="Needed"/>) or it does not open.</summary>
    public static bool Open(ref byte[] data, string? password, out string problem)
    {
        problem = "";
        if (!IsLocked(data)) return true;
        if (password == null) { problem = Needed; return false; }
        var plain = Unlock(data, password, out problem);
        if (plain == null) return false;
        data = plain;
        return true;
    }

    /// <summary>The 32-byte key: PBKDF2 with SHA-256 over the password as UTF-8 (normalized, so the same password typed on
    /// two systems gives the same key).</summary>
    static byte[] Key(string password, byte[] salt, int iterations)
    {
        var bytes = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));
        try { return Rfc2898DeriveBytes.Pbkdf2(bytes, salt, iterations, HashAlgorithmName.SHA256, KeyBytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}
