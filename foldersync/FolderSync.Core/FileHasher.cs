using System.Buffers;
using System.Security.Cryptography;

namespace FolderSync.Core;

// Потоковый SHA-256: не читает файл в память целиком и умеет отменяться
// между блоками. Возвращает hex в верхнем регистре.
public static class FileHasher
{
	private const int BufferSize = 128 * 1024;

	public static string Hash(Stream stream, CancellationToken cancellationToken = default, Action<int>? onRead = null)
	{
		ArgumentNullException.ThrowIfNull(stream);

		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);

		try
		{
			int read;
			while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
			{
				cancellationToken.ThrowIfCancellationRequested();
				hash.AppendData(buffer, 0, read);
				onRead?.Invoke(read);
			}
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}

		return Convert.ToHexString(hash.GetHashAndReset());
	}
}
