using System.Security.Cryptography;

namespace StartLauncher.Core.Library;

/// <summary>File helpers: atomic temp+replace writes, sharing-violation retries, hashing.</summary>
public static class AtomicFile
{
    public const int ReadAttempts = 3;
    public static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Writes <c>&lt;path&gt;.tmp</c> in the same folder, flushes to disk, then <see cref="File.Replace(string,string,string?)"/>
    /// (or <see cref="File.Move(string,string)"/> if the target does not exist). On failure the original file is untouched
    /// and the temp file is removed (NFR-07).
    /// </summary>
    public static void Write(string path, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes);
                fs.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best effort */ }
            throw;
        }
    }

    /// <summary>Reads all bytes, retrying on sharing violations (3 attempts, 200 ms apart, §8.3).</summary>
    public static byte[] ReadWithRetry(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var ms = new MemoryStream();
                fs.CopyTo(ms);
                return ms.ToArray();
            }
            catch (IOException ex) when (attempt < ReadAttempts && IsSharingViolation(ex))
            {
                Thread.Sleep(ReadRetryDelay);
            }
        }
    }

    public static bool IsSharingViolation(IOException ex)
    {
        var code = ex.HResult & 0xFFFF;
        return code is 32 or 33; // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
    }

    /// <summary>Lowercase hex SHA-256.</summary>
    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
