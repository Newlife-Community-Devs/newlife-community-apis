namespace Newlife.Application.Common.Models;

/// <summary>
/// A stored object as verified from the backing storage: its real size and
/// the first bytes of its content (for signature sniffing).
/// </summary>
public sealed record StoredObject(long SizeBytes, byte[] Head);
