using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Quishot;

// Retain a small identity for each output instead of keeping the files open
// or rereading a multi-gigabyte video when the user stops recording.
internal readonly record struct CaptureFile(uint Volume, uint IdHigh, uint IdLow, long Size, long Written)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes, CreatedLow, CreatedHigh, AccessedLow, AccessedHigh;
        public uint WrittenLow, WrittenHigh, Volume, SizeHigh, SizeLow, Links, IdHigh, IdLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);

    private static CaptureFile Inspect(FileStream file)
    {
        if (!GetFileInformationByHandle(file.SafeFileHandle, out var info))
            throw new IOException("Windows could not verify this capture.");
        return new(info.Volume, info.IdHigh, info.IdLow, ((long)info.SizeHigh << 32) | info.SizeLow,
            ((long)info.WrittenHigh << 32) | info.WrittenLow);
    }

    public static CaptureFile? Read(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).LinkTarget != null) return null;
            using var input = File.OpenRead(path);
            return Inspect(input);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A locked or unavailable file must not prevent in-memory edits.
            return null;
        }
    }

    public static bool Current(string path, CaptureFile? expected) =>
        expected != null && Read(path) == expected;

    public static void Verify(FileStream input, CaptureFile? expected)
    {
        // Check the same handle used to write the ZIP. A path-only check can
        // refer to a different file by the time the archive opens it.
        if (expected == null || Inspect(input) != expected || new FileInfo(input.Name).LinkTarget != null)
            throw new IOException("A capture or marked frame changed. Take a new capture.");
    }

    public static void WriteNew(string path, byte[] data)
    {
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(data);
    }

    // Publish generated settings and artwork in one move, without opening
    // an existing destination for writing or leaving a partially written file.
    public static void WriteAtomic(string path, Action<Stream> write)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                write(stream);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
