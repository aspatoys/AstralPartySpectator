using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Extensions.Options;
using Spectator.Shared.Storage;

namespace Spectator.Api.Engine;

/// <summary>
/// Loads the extracted game protobuf schema once per process with cached parser delegates and property accessors.
/// </summary>
public sealed class ProtocolMessages : IDisposable
{
    public const short CmdLogin = 5001;
    public const short CmdHeartbeat = 5003;
    public const short CmdWatchJoin = 5191;
    public const short CmdWatchRefresh = 5193;
    public const short CmdWatchExit = 5195;

    private readonly string directory;
    private readonly object initGate = new();
    private readonly ConcurrentDictionary<string, Type> messageTypes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Func<byte[], object>> parsers = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo> PropertyCache = new();

    private SchemaContext? context;
    private Assembly? schema;
    private Type? messageInterface;
    private Type? byteString;
    private MethodInfo? toByteArray;
    private bool disposed;

    public ProtocolMessages(IOptions<SpectatorOptions> options)
        : this(options.Value.ProtocolDirectory)
    {
    }

    public ProtocolMessages(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        this.directory = Path.GetFullPath(directory);
    }

    public bool IsLoaded => schema is not null;
    public string? AssemblyVersion => schema?.GetName().Version?.ToString();
    public string? AssemblyMvid => schema?.ManifestModule.ModuleVersionId.ToString();

    public void EnsureLoaded()
    {
        if (schema is not null) return;
        lock (initGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (schema is not null) return;

            var runtime = Path.Combine(directory, "AstralParty.Runtime.dll");
            var protobuf = Path.Combine(directory, "Google.Protobuf.Runtime.dll");
            if (!File.Exists(runtime)) throw new FileNotFoundException("Extracted protocol schema was not found.", runtime);
            if (!File.Exists(protobuf)) throw new FileNotFoundException("Extracted protobuf runtime was not found.", protobuf);

            var ctx = new SchemaContext(directory);
            try
            {
                var protoAsm = ctx.LoadFromAssemblyPath(protobuf);
                var schemaAsm = ctx.LoadFromAssemblyPath(runtime);
                var msgIface = protoAsm.GetType("Google.Protobuf.IMessage", true)!;
                var bsType = protoAsm.GetType("Google.Protobuf.ByteString", true)!;
                var extensions = protoAsm.GetType("Google.Protobuf.MessageExtensions", true)!;
                var toBytes = extensions.GetMethod("ToByteArray", BindingFlags.Public | BindingFlags.Static, null, [msgIface], null)
                    ?? throw new MissingMethodException(extensions.FullName, "ToByteArray(IMessage)");

                context = ctx;
                messageInterface = msgIface;
                byteString = bsType;
                toByteArray = toBytes;
                schema = schemaAsm;
            }
            catch
            {
                ctx.Unload();
                throw;
            }
        }
    }

    public object Create(string fullName, IDictionary<string, object?>? properties = null)
    {
        EnsureLoaded();
        var type = MessageType(fullName);
        var message = Activator.CreateInstance(type)!;
        if (properties is not null)
        {
            foreach (var kv in properties) Set(message, kv.Key, kv.Value);
        }
        return message;
    }

    public byte[] MessageBytes(object message)
    {
        EnsureLoaded();
        RequireMessage(message);
        RejectDevLogin(message);
        return (byte[])toByteArray!.Invoke(null, [message])!;
    }

    public object Parse(string fullName, byte[] payload)
    {
        EnsureLoaded();
        ArgumentNullException.ThrowIfNull(payload);
        var parseFn = parsers.GetOrAdd(fullName, CreateParser);
        var message = parseFn(payload);
        RejectDevLogin(message);
        return message;
    }

    private Func<byte[], object> CreateParser(string fullName)
    {
        var type = MessageType(fullName);
        var parser = type.GetProperty("Parser", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            ?? throw new MissingMemberException(type.FullName, "Parser");
        var method = parser.GetType().GetMethod("ParseFrom", [typeof(byte[])])
            ?? throw new MissingMethodException(parser.GetType().FullName, "ParseFrom(byte[])");
        return bytes => method.Invoke(parser, [bytes])!;
    }

    public static object? Get(object message, string propertyName)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Property(message.GetType(), propertyName).GetValue(message);
    }

    public static object? TryGet(object message, string propertyName)
    {
        ArgumentNullException.ThrowIfNull(message);
        var type = message.GetType();
        if (PropertyCache.TryGetValue((type, propertyName), out var cached))
            return cached.GetValue(message);
        var prop = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
        if (prop is null) return null;
        PropertyCache[(type, propertyName)] = prop;
        return prop.GetValue(message);
    }

    public static IEnumerable<object> Enumerable(object message, string propertyName)
    {
        var value = Get(message, propertyName);
        if (value is null) return [];
        if (value is string || value is not IEnumerable sequence)
            throw new ArgumentException($"{propertyName} is not a collection.", nameof(propertyName));
        return sequence.Cast<object>();
    }

    public void Set(object message, string propertyName, object? value)
    {
        EnsureLoaded();
        RequireMessage(message);
        var property = Property(message.GetType(), propertyName);
        if (message.GetType().FullName == "party.protocol.ConnectC2S" && propertyName == "Dev" && value is not null)
            throw new InvalidOperationException("Dev authentication is disabled.");
        if (property.SetMethod is not null)
        {
            var converted = ConvertValue(property.PropertyType, value);
            if (message.GetType().FullName == "party.protocol.ConnectC2S" && propertyName == "Auth" &&
                converted?.ToString() == "Dev")
                throw new InvalidOperationException("Dev authentication is disabled.");
            property.SetValue(message, converted);
            return;
        }
        var collection = property.GetValue(message) ?? throw new InvalidOperationException("Collection field is null.");
        if (value is string || value is not IEnumerable items)
            throw new ArgumentException($"{propertyName} requires a collection.", nameof(value));
        var args = property.PropertyType.GetGenericArguments();
        if (args.Length != 1 || property.PropertyType.FullName?.StartsWith("Google.Protobuf.Collections.RepeatedField`1", StringComparison.Ordinal) != true)
            throw new ArgumentException($"{propertyName} is not a writable scalar or repeated field.", nameof(propertyName));
        var convertedItems = items.Cast<object?>().Select(item => ConvertValue(args[0], item)).ToArray();
        property.PropertyType.GetMethod("Clear", Type.EmptyTypes)!.Invoke(collection, null);
        var add = property.PropertyType.GetMethod("Add", [args[0]])!;
        foreach (var item in convertedItems) add.Invoke(collection, [item]);
    }

    private object? ConvertValue(Type target, object? value)
    {
        if (value is null)
        {
            if (target.IsValueType) throw new ArgumentException($"Null cannot be assigned to {target.Name}.");
            return null;
        }
        if (target.IsInstanceOfType(value)) return value;
        if (target.IsEnum)
            return value is string text
                ? Enum.Parse(target, text, ignoreCase: true)
                : Enum.ToObject(target, Convert.ChangeType(value, Enum.GetUnderlyingType(target), CultureInfo.InvariantCulture)!);
        if (target == byteString && value is byte[] bytes)
            return byteString!.GetMethod("CopyFrom", [typeof(byte[])])!.Invoke(null, [bytes]);
        if (messageInterface!.IsAssignableFrom(target) && value is IDictionary<string, object?> fields)
            return Create(target.FullName!, fields);
        return Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
    }

    private Type MessageType(string fullName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        return messageTypes.GetOrAdd(fullName, name =>
        {
            var type = schema!.GetType(name, throwOnError: true)!;
            if (!messageInterface!.IsAssignableFrom(type))
                throw new ArgumentException($"{name} is not a protobuf message.", nameof(fullName));
            return type;
        });
    }

    private void RequireMessage(object message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!messageInterface!.IsInstanceOfType(message))
            throw new ArgumentException("Expected a protobuf message from this schema context.", nameof(message));
    }

    private static PropertyInfo Property(Type type, string name) =>
        PropertyCache.GetOrAdd((type, name), static key =>
            key.Item1.GetProperty(key.Item2, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingMemberException(key.Item1.FullName, key.Item2));

    private static void RejectDevLogin(object message)
    {
        if (message.GetType().FullName == "party.protocol.ConnectC2S" &&
            (Get(message, "Auth")?.ToString() == "Dev" || Get(message, "Dev") is not null))
        {
            throw new InvalidOperationException("Dev authentication is disabled.");
        }
    }

    public void Dispose()
    {
        lock (initGate)
        {
            if (disposed) return;
            disposed = true;
            schema = null;
            context?.Unload();
            context = null;
        }
    }

    private sealed class SchemaContext(string directory) : AssemblyLoadContext(isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var simpleName = assemblyName.Name;
            if (simpleName is null || simpleName is "mscorlib" or "netstandard" or "System" ||
                simpleName.StartsWith("System.", StringComparison.Ordinal) ||
                simpleName.StartsWith("Unity", StringComparison.Ordinal))
            {
                return null;
            }
            var candidate = Path.Combine(directory, simpleName + ".dll");
            return File.Exists(candidate) ? LoadFromAssemblyPath(candidate) : null;
        }
    }
}
