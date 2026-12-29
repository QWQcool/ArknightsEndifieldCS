using System.Buffers.Binary;
using Endfield.Proto;
using Google.Protobuf;

namespace Endfield.Server.Network;

public static class Crc32Ieee
{
    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var bit = 0; bit < 8; bit++)
            {
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            }
            table[i] = c;
        }
        return table;
    }

    public static uint Compute(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return ~crc;
    }
}

public enum FrameReadError
{
    None,
    EndOfStream,
    HeadDecodeError,
    InvalidMessageId,
    ChecksumMismatch
}

public readonly record struct PacketFrame(CSHead Head, byte[] Body);

/// <summary>
/// Plaintext TCP wire frame codec:
///   [u8 head_len][u16le body_len][CSHead protobuf][body protobuf]
/// </summary>
public static class PacketFrameCodec
{
    public const int MaxBodyBytes = ushort.MaxValue;

    public static byte[] Encode(int msgId, ulong upSeqId, ulong downSeqId, IMessage bodyMessage)
    {
        var bodyBytes = bodyMessage.ToByteArray();
        if (bodyBytes.Length > ushort.MaxValue)
            throw new InvalidOperationException(
                $"Message {bodyMessage.GetType().Name} body length {bodyBytes.Length} exceeds u16 frame limit ({ushort.MaxValue}).");

        var head = new CSHead
        {
            Msgid = msgId,
            UpSeqid = upSeqId,
            DownSeqid = downSeqId,
            TotalPackCount = 0,
            Checksum = Crc32Ieee.Compute(bodyBytes)
        };
        var headBytes = head.ToByteArray();
        if (headBytes.Length > byte.MaxValue)
            throw new InvalidOperationException($"CSHead length {headBytes.Length} exceeds u8 frame limit.");

        var packet = new byte[3 + headBytes.Length + bodyBytes.Length];
        packet[0] = (byte)headBytes.Length;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(1, 2), (ushort)bodyBytes.Length);
        headBytes.CopyTo(packet.AsSpan(3));
        bodyBytes.CopyTo(packet.AsSpan(3 + headBytes.Length));
        return packet;
    }

    public static async ValueTask<(PacketFrame Frame, FrameReadError Error)> ReadAsync(
        Stream stream,
        bool validateCsMessageId,
        CancellationToken ct)
    {
        var prefix = new byte[3];
        if (!await ReadExactAsync(stream, prefix, ct))
            return (default, FrameReadError.EndOfStream);

        int headLen = prefix[0];
        int bodyLen = BinaryPrimitives.ReadUInt16LittleEndian(prefix.AsSpan(1, 2));
        var payload = new byte[headLen + bodyLen];
        if (payload.Length > 0 && !await ReadExactAsync(stream, payload, ct))
            return (default, FrameReadError.EndOfStream);

        return ParsePayload(payload, headLen, bodyLen, validateCsMessageId);
    }

    public static (PacketFrame Frame, FrameReadError Error, int Consumed) ReadFromSpan(
        ReadOnlySpan<byte> buffer,
        bool validateCsMessageId)
    {
        if (buffer.Length == 0)
            return (default, FrameReadError.EndOfStream, 0);
        if (buffer.Length < 3)
            return (default, FrameReadError.HeadDecodeError, 0);

        int headLen = buffer[0];
        int bodyLen = BinaryPrimitives.ReadUInt16LittleEndian(buffer.Slice(1, 2));
        var total = 3 + headLen + bodyLen;
        if (buffer.Length < total)
            return (default, FrameReadError.HeadDecodeError, 0);

        var (frame, err) = ParsePayload(buffer.Slice(3, headLen + bodyLen), headLen, bodyLen, validateCsMessageId);
        return (frame, err, total);
    }

    private static (PacketFrame Frame, FrameReadError Error) ParsePayload(
        ReadOnlySpan<byte> payload,
        int headLen,
        int bodyLen,
        bool validateCsMessageId)
    {
        CSHead head;
        try
        {
            head = CSHead.Parser.ParseFrom(payload[..headLen]);
        }
        catch
        {
            return (default, FrameReadError.HeadDecodeError);
        }

        var idValid = validateCsMessageId
            ? MessageRegistry.IsValidCsMessageId(head.Msgid)
            : MessageRegistry.IsValidScMessageId(head.Msgid);
        if (!idValid)
            return (default, FrameReadError.InvalidMessageId);

        var bodySpan = payload.Slice(headLen, bodyLen);
        var checksum = Crc32Ieee.Compute(bodySpan);
        if (checksum != head.Checksum)
            return (default, FrameReadError.ChecksumMismatch);

        return (new PacketFrame(head, bodySpan.ToArray()), FrameReadError.None);
    }

    private static async ValueTask<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct);
            if (read == 0)
                return false;
            offset += read;
        }
        return true;
    }
}
