using System;
using System.Buffers;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Soenneker.Quark.Gen.Lucide.BuildTasks;

internal static class MetadataHash
{
    public static string Compute(List<string> entries)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(16384);
        IncrementalHash? hash = null;
        try
        {
            int written = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                string entry = entries[i];
                int required = Encoding.UTF8.GetMaxByteCount(entry.Length) + 1;
                if (required > buffer.Length - written)
                {
                    if (written != 0)
                    {
                        hash ??= IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        hash.AppendData(buffer.AsSpan(0, written));
                        written = 0;
                    }

                    if (required > buffer.Length)
                    {
                        byte[] larger = ArrayPool<byte>.Shared.Rent(required);
                        ArrayPool<byte>.Shared.Return(buffer);
                        buffer = larger;
                    }
                }

                if (i != 0)
                    buffer[written++] = (byte)'\n';
                written += Encoding.UTF8.GetBytes(entry.AsSpan(), buffer.AsSpan(written));
            }

            ReadOnlySpan<byte> last = buffer.AsSpan(0, written);
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            if (hash is null)
                SHA256.HashData(last, digest);
            else
            {
                hash.AppendData(last);
                hash.GetHashAndReset(digest);
            }

            return Convert.ToHexString(digest);
        }
        finally
        {
            hash?.Dispose();
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
