using System.Text;

namespace Ogive.Setup;

/// <summary>The setup exe is this program with the portable build appended as a zip, then the zip's length
/// (8 bytes, little-endian) and a mark. The .NET single-file host finds its own bundle from an offset written inside
/// it, so bytes after the end are left alone. The program without what was appended is the uninstaller.</summary>
public static class Payload
{
    public static readonly byte[] Mark = Encoding.ASCII.GetBytes("OGIVEPK1");
    public const int TrailerLength = 16;

    /// <summary>Writes <paramref name="program"/> then <paramref name="zip"/> and the trailer to <paramref name="output"/>.</summary>
    public static void Append(Stream program, Stream zip, Stream output)
    {
        program.CopyTo(output);
        long start = output.Position;
        zip.CopyTo(output);
        long length = output.Position - start;
        output.Write(BitConverter.GetBytes(length).AsSpan());
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException();
        output.Write(Mark);
    }

    /// <summary>Where the zip is in a setup exe: its offset and length; null when the file carries none (the
    /// uninstaller) or its trailer does not add up.</summary>
    public static (long Offset, long Length)? Find(Stream exe)
    {
        if (!exe.CanSeek || exe.Length < TrailerLength + 22) return null;   // 22: the least zip (its end record)
        exe.Seek(-TrailerLength, SeekOrigin.End);
        var trailer = new byte[TrailerLength];
        exe.ReadExactly(trailer);
        if (!trailer.AsSpan(8).SequenceEqual(Mark)) return null;
        long length = BitConverter.ToInt64(trailer, 0);
        long offset = exe.Length - TrailerLength - length;
        if (length < 22 || offset < 0) return null;
        return (offset, length);
    }

    /// <summary>A read-only view of part of a stream (the zip inside the exe).</summary>
    public sealed class Slice(Stream inner, long offset, long length) : Stream
    {
        long _pos;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _pos; set => _pos = Math.Clamp(value, 0, length); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int off, int count)
        {
            long left = length - _pos;
            if (left <= 0) return 0;
            inner.Seek(offset + _pos, SeekOrigin.Begin);
            int n = inner.Read(buffer, off, (int)Math.Min(count, left));
            _pos += n;
            return n;
        }
        public override long Seek(long o, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => o, SeekOrigin.Current => _pos + o, _ => length + o,
        };
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int off, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}
