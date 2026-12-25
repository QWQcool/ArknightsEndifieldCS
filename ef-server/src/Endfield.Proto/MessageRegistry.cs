using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Google.Protobuf;
using Google.Protobuf.Reflection;

namespace Endfield.Proto;

/// <summary>
/// Runtime bidirectional registry between CSMessageID / SCMessageID and generated IMessage types &amp; parsers.
/// Built dynamically from the compiled protobuf FileDescriptor so it stays 100% in sync with endfield.proto.
/// </summary>
public static class MessageRegistry
{
    private static readonly FrozenDictionary<Type, int> ScTypeToId;
    private static readonly FrozenDictionary<Type, int> CsTypeToId;
    private static readonly FrozenDictionary<int, MessageEntry> CsIdToEntry;
    private static readonly FrozenDictionary<int, MessageEntry> ScIdToEntry;
    private static readonly FrozenDictionary<int, string> CsIdToEnumName;
    private static readonly FrozenDictionary<int, string> ScIdToEnumName;

    public sealed record MessageEntry(int MsgId, string ProtoName, Type ClrType, MessageParser Parser);

    static MessageRegistry()
    {
        var descriptor = EndfieldNormalizedReflection.Descriptor;

        var csEnumDesc = descriptor.EnumTypes.Single(e => e.Name == "CSMessageID");
        var scEnumDesc = descriptor.EnumTypes.Single(e => e.Name == "SCMessageID");

        var csNameToId = new Dictionary<string, int>(StringComparer.Ordinal);
        var csIdToEnum = new Dictionary<int, string>();
        foreach (var v in csEnumDesc.Values)
        {
            csNameToId[v.Name] = v.Number;
            csIdToEnum[v.Number] = v.Name;
        }

        var scNameToId = new Dictionary<string, int>(StringComparer.Ordinal);
        var scIdToEnum = new Dictionary<int, string>();
        foreach (var v in scEnumDesc.Values)
        {
            scNameToId[v.Name] = v.Number;
            scIdToEnum[v.Number] = v.Name;
        }

        var csTypeToId = new Dictionary<Type, int>();
        var scTypeToId = new Dictionary<Type, int>();
        var csIdToEntry = new Dictionary<int, MessageEntry>();
        var scIdToEntry = new Dictionary<int, MessageEntry>();

        foreach (var msg in descriptor.MessageTypes)
        {
            if (msg.Name.StartsWith("CS_", StringComparison.Ordinal))
            {
                var enumKey = ToPascalCase(msg.Name);
                if (csNameToId.TryGetValue(enumKey, out var id))
                {
                    csTypeToId[msg.ClrType] = id;
                    csIdToEntry[id] = new MessageEntry(id, msg.Name, msg.ClrType, msg.Parser);
                }
            }
            else if (msg.Name.StartsWith("SC_", StringComparison.Ordinal))
            {
                var enumKey = ToPascalCase(msg.Name);
                if (scNameToId.TryGetValue(enumKey, out var id))
                {
                    scTypeToId[msg.ClrType] = id;
                    scIdToEntry[id] = new MessageEntry(id, msg.Name, msg.ClrType, msg.Parser);
                }
            }
        }

        CsTypeToId = csTypeToId.ToFrozenDictionary();
        ScTypeToId = scTypeToId.ToFrozenDictionary();
        CsIdToEntry = csIdToEntry.ToFrozenDictionary();
        ScIdToEntry = scIdToEntry.ToFrozenDictionary();
        CsIdToEnumName = csIdToEnum.ToFrozenDictionary();
        ScIdToEnumName = scIdToEnum.ToFrozenDictionary();
    }

    public static int CsCount => CsIdToEntry.Count;
    public static int ScCount => ScIdToEntry.Count;

    public static bool IsValidCsMessageId(int msgId) => CsIdToEnumName.ContainsKey(msgId);
    public static bool IsValidScMessageId(int msgId) => ScIdToEnumName.ContainsKey(msgId);

    public static string GetCsName(int msgId) =>
        CsIdToEnumName.TryGetValue(msgId, out var name) ? name : $"UnknownCS({msgId})";

    public static string GetScName(int msgId) =>
        ScIdToEnumName.TryGetValue(msgId, out var name) ? name : $"UnknownSC({msgId})";

    public static int GetScMessageId(IMessage message) =>
        ScTypeToId.TryGetValue(message.GetType(), out var id)
            ? id
            : throw new InvalidOperationException($"Message type {message.GetType().Name} is not registered in SCMessageID.");

    public static int GetScMessageId<T>() where T : IMessage<T> =>
        ScTypeToId.TryGetValue(typeof(T), out var id)
            ? id
            : throw new InvalidOperationException($"Message type {typeof(T).Name} is not registered in SCMessageID.");

    public static int GetCsMessageId(IMessage message) =>
        CsTypeToId.TryGetValue(message.GetType(), out var id)
            ? id
            : throw new InvalidOperationException($"Message type {message.GetType().Name} is not registered in CSMessageID.");

    public static int GetCsMessageId<T>() where T : IMessage<T> =>
        CsTypeToId.TryGetValue(typeof(T), out var id)
            ? id
            : throw new InvalidOperationException($"Message type {typeof(T).Name} is not registered in CSMessageID.");

    public static bool TryGetCsEntry(int msgId, [NotNullWhen(true)] out MessageEntry? entry) =>
        CsIdToEntry.TryGetValue(msgId, out entry);

    public static bool TryGetScEntry(int msgId, [NotNullWhen(true)] out MessageEntry? entry) =>
        ScIdToEntry.TryGetValue(msgId, out entry);

    private static string ToPascalCase(string snake)
    {
        var sb = new StringBuilder(snake.Length);
        var wordStart = true;
        foreach (var ch in snake)
        {
            if (ch == '_')
            {
                wordStart = true;
                continue;
            }
            sb.Append(wordStart ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch));
            wordStart = false;
        }
        return sb.ToString();
    }
}
