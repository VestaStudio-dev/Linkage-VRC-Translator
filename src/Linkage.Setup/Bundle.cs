using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace VrcTranslator.Setup;

/// <summary>Metadata stored in the 60-byte footer at the end of VrcTranslator-Setup.exe. Only a digital signature comes after it.</summary>
public sealed class BundleFooter(long offset, long length, byte[] sha256, int version)
{
    public long Offset { get; } = offset;
    public long Length { get; } = length;
    public byte[] Sha256 { get; } = sha256;
    public int Version { get; } = version;
}

/// <summary>
/// Joins the small setup stub, the payload zip and a fixed footer into one executable,
/// and reads and verifies the payload back without loading it into memory.
/// </summary>
public static class Bundle
{
    /// <summary>What installed copies read to find out about this version. It belongs to every release on GitHub.</summary>
    public const string NewestName = "latest.json";

    /// <summary>Writes <see cref="NewestName"/> beside a finished setup file.</summary>
    public static void Announce(string setup, string version)
    {
        using var file = File.OpenRead(setup);
        using var sha256 = SHA256.Create();
        var hash = string.Concat(sha256.ComputeHash(file).Select(part => part.ToString("x2")));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(setup))!, NewestName),
            $"{{ \"version\": \"{version}\", \"size\": {file.Length}, \"sha256\": \"{hash}\" }}\n");
    }

    public const int FormatVersion = 1;
    public const long LargestStub = 4_000_000;
    public const int FooterSize = 8 + 8 + 32 + 4 + 8;

    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("VRCSETUP");

    /// <summary>Builds <paramref name="outputPath"/> from <paramref name="stubPath"/> + <paramref name="zipPath"/> + footer.</summary>
    public static BundleFooter Pack(string stubPath, string zipPath, string outputPath)
    {
        var fullOutput = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOutput)!);
        var partial = fullOutput + ".part";
        try
        {
            long offset;
            long length;
            byte[] sha256;

            using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using (var stub = new FileStream(stubPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    stub.CopyTo(output);
                    offset = output.Position;
                }
                if (offset is <= 0 or > LargestStub) throw new InvalidDataException("Setup stub executable is empty or too large.");

                using (var zip = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    var buffer = new byte[1 << 17];
                    long copied = 0;
                    int read;
                    while ((read = zip.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                        hash.AppendData(buffer, 0, read);
                        copied += read;
                    }
                    length = copied;
                    sha256 = hash.GetHashAndReset();
                }
                if (length <= 0) throw new InvalidDataException("Payload zip is empty.");

                var footer = new BundleFooter(offset, length, sha256, FormatVersion);
                WriteFooter(output, footer);
                output.Flush();
            }

            InstallPaths.ReplaceFile(partial, fullOutput);
            return new BundleFooter(offset, length, sha256, FormatVersion);
        }
        catch
        {
            try
            {
                if (File.Exists(partial)) File.Delete(partial);
            }
            catch
            {
                // Ignore cleanup error so the real failure stays visible.
            }
            throw;
        }
    }

    public static void WriteFooter(Stream stream, BundleFooter footer)
    {
        if (footer.Sha256.Length != 32) throw new ArgumentException("SHA-256 must be 32 bytes.");
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(footer.Offset);
        writer.Write(footer.Length);
        writer.Write(footer.Sha256);
        writer.Write(footer.Version);
        writer.Write(Magic);
    }

    /// <summary>
    /// Reads the footer if this executable carries a payload. Returns null for the bare uninstaller,
    /// and throws <see cref="SetupException"/> if a footer is present but corrupted or of an unknown version.
    /// </summary>
    public static BundleFooter? TryReadFooter(Stream stream)
    {
        if (!stream.CanSeek) throw new ArgumentException("Bundle stream must be seekable.", nameof(stream));

        // A signature begins at a multiple of eight, so up to seven empty bytes can lie before it.
        var signature = SignatureStart(stream);
        var end = signature ?? stream.Length;
        var bytes = new byte[FooterSize];
        for (var gap = 0; ; gap++, end--)
        {
            if (end < FooterSize || gap > (signature == null ? 0 : 7)) return null;
            stream.Seek(end - FooterSize, SeekOrigin.Begin);
            ReadExact(stream, bytes, 0, FooterSize);
            if (bytes.Skip(FooterSize - Magic.Length).SequenceEqual(Magic)) break;
        }

        var offset = BitConverter.ToInt64(bytes, 0);
        var length = BitConverter.ToInt64(bytes, 8);
        var sha256 = new byte[32];
        Buffer.BlockCopy(bytes, 16, sha256, 0, 32);
        var version = BitConverter.ToInt32(bytes, 48);

        var dataEnd = end - FooterSize;
        if (version != FormatVersion || offset <= 0 || length <= 0 || offset > dataEnd || length != dataEnd - offset)
            throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"));

        return new BundleFooter(offset, length, sha256, version);
    }

    public static BundleFooter? TryReadFooter(string executablePath)
    {
        using var stream = OpenSharedRead(executablePath);
        return TryReadFooter(stream);
    }

    /// <summary>Checks the SHA-256 of the embedded zip against the footer before anything is unpacked.</summary>
    public static bool VerifyHash(Stream stream, BundleFooter footer, Action<double>? onProgress, CancellationToken cancel)
    {
        stream.Seek(footer.Offset, SeekOrigin.Begin);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 17];
        long remaining = footer.Length;
        while (remaining > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var toRead = (int)Math.Min(buffer.Length, remaining);
            var read = stream.Read(buffer, 0, toRead);
            if (read <= 0) return false;
            hash.AppendData(buffer, 0, read);
            remaining -= read;
            onProgress?.Invoke((double)(footer.Length - remaining) / footer.Length);
        }
        var actual = hash.GetHashAndReset();
        return actual.SequenceEqual(footer.Sha256);
    }

    /// <summary>
    /// Finds the place in the header of a Windows program that says where its digital signature is.
    /// Null if this is no program, or one without such a place.
    /// </summary>
    private static (int Checksum, int Signature)? FindSignatureEntry(Stream stream)
    {
        var header = new byte[4096];
        var count = 0;
        stream.Seek(0, SeekOrigin.Begin);
        while (count < header.Length && stream.Read(header, count, header.Length - count) is > 0 and var read) count += read;

        if (count < 64 || header[0] != 'M' || header[1] != 'Z') return null;
        var pe = BitConverter.ToInt32(header, 0x3C);
        // 24 bytes, then at most 152 up to the end of the entry.
        if (pe < 64 || pe > count - 176 || BitConverter.ToUInt32(header, pe) != 0x4550) return null;
        var optional = pe + 24;
        int? directories = BitConverter.ToUInt16(header, optional) switch { 0x10B => 96, 0x20B => 112, _ => null };
        // The fifth of them is the signature.
        if (directories is not { } first || BitConverter.ToUInt32(header, optional + first - 4) < 5) return null;
        return (optional + 64, optional + first + 4 * 8);
    }

    /// <summary>Where the digital signature at the end of the file begins, or null without one.</summary>
    private static long? SignatureStart(Stream stream)
    {
        if (FindSignatureEntry(stream) is not { } entry) return null;
        var bytes = new byte[8];
        stream.Seek(entry.Signature, SeekOrigin.Begin);
        ReadExact(stream, bytes, 0, bytes.Length);
        long start = BitConverter.ToUInt32(bytes, 0), length = BitConverter.ToUInt32(bytes, 4);
        return start > 0 && length > 0 && start + length == stream.Length ? start : null;
    }

    /// <summary>Writes the bare executable without the zip, footer or signature, to serve as uninstall.exe.</summary>
    public static void CopyStub(Stream source, long stubLength, string destinationPath, CancellationToken cancel)
    {
        source.Seek(0, SeekOrigin.Begin);
        using var output = new FileStream(destinationPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var buffer = new byte[1 << 16];
        long remaining = stubLength;
        while (remaining > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var toRead = (int)Math.Min(buffer.Length, remaining);
            var read = source.Read(buffer, 0, toRead);
            if (read <= 0) throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"));
            output.Write(buffer, 0, read);
            remaining -= read;
        }

        // The signature was for the whole setup. Without this, the header would lead to a place behind the end of the file.
        if (FindSignatureEntry(output) is not { } entry) return;
        output.Seek(entry.Signature, SeekOrigin.Begin);
        output.Write(new byte[8], 0, 8);
        output.Seek(entry.Checksum, SeekOrigin.Begin);
        output.Write(new byte[4], 0, 4);
    }

    public static FileStream OpenSharedRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static void ReadExact(Stream stream, byte[] buffer, int offset, int count)
    {
        var total = 0;
        while (total < count)
        {
            var read = stream.Read(buffer, offset + total, count - total);
            if (read <= 0) throw new EndOfStreamException();
            total += read;
        }
    }
}

/// <summary>Seekable read-only view over one byte range of a larger stream, for reading the embedded zip in place.</summary>
public sealed class SliceStream : Stream
{
    private readonly Stream _inner;
    private readonly long _offset;
    private readonly long _length;
    private long _position;

    public SliceStream(Stream inner, long offset, long length)
    {
        if (!inner.CanSeek || !inner.CanRead) throw new ArgumentException("Stream must be readable and seekable.", nameof(inner));
        if (offset < 0 || length < 0 || offset > inner.Length || length > inner.Length - offset)
            throw new ArgumentOutOfRangeException(nameof(length));
        (_inner, _offset, _length) = (inner, offset, length);
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set
        {
            if (value < 0 || value > _length) throw new ArgumentOutOfRangeException(nameof(value));
            _position = value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var remaining = _length - _position;
        if (remaining <= 0) return 0;
        var toRead = (int)Math.Min(count, remaining);
        _inner.Seek(_offset + _position, SeekOrigin.Begin);
        var read = _inner.Read(buffer, offset, toRead);
        _position += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        var target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        if (target < 0 || target > _length) throw new IOException("Attempted to seek outside the payload.");
        _position = target;
        return _position;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
