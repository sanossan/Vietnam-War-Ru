using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;

if (args.Length != 2)
{
    Console.Error.WriteLine("Inventory <Steam game directory> <output directory>");
    return 2;
}

var gameData = Path.Combine(args[0], "Vietnam War_Data");
var output = args[1];
Directory.CreateDirectory(output);
var Utf8 = Encoding.UTF8;
var json = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
using var literals = Create("literals.jsonl");
using var labels = Create("scene-text.jsonl");
using var candidates = Create("asset-candidates.jsonl");
using var scenes = Create("scenes.jsonl");

var metadata = File.ReadAllBytes(Path.Combine(gameData, "il2cpp_data", "Metadata", "global-metadata.dat"));
if (BitConverter.ToUInt32(metadata) != 0xFAB11BAF || BitConverter.ToUInt32(metadata, 4) != 27)
    throw new InvalidDataException("Unsupported IL2CPP metadata.");

int literalStart = BitConverter.ToInt32(metadata, 8);
int literalSize = BitConverter.ToInt32(metadata, 12);
int literalData = BitConverter.ToInt32(metadata, 16);
for (int offset = literalStart; offset < literalStart + literalSize; offset += 8)
{
    int length = BitConverter.ToInt32(metadata, offset);
    int start = BitConverter.ToInt32(metadata, offset + 4);
    Write(literals, new { id = (offset - literalStart) / 8, source = Utf8.GetString(metadata, literalData + start, length) });
}

var sceneNames = Regex.Matches(Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(gameData, "globalgamemanagers"))),
    @"Assets/[^\x00-\x1f]{1,220}\.unity").Select(m => m.Value).ToArray();
for (int index = 0; index < sceneNames.Length; index++)
    Write(scenes, new { file = $"level{index}", path = sceneNames[index] });

var files = Directory.EnumerateFiles(gameData)
    .Where(path => Path.GetFileName(path) == "globalgamemanagers" || path.EndsWith(".assets") ||
        Regex.IsMatch(Path.GetFileName(path), @"^level\d+$"))
    .OrderBy(Path.GetFileName, StringComparer.Ordinal).ToArray();
var scripts = new Dictionary<(string File, long Id), string>();
foreach (var path in files)
{
    using var asset = new SerializedFile(path);
    foreach (var entry in asset.Objects.Where(o => o.ClassId == 115))
    {
        var bytes = asset.ReadPrefix(entry, 4096);
        if (ReadString(bytes, 0) is { } name)
            scripts[(asset.Name, entry.Id)] = name;
    }
}

foreach (var path in files)
{
    using var asset = new SerializedFile(path);
    foreach (var entry in asset.Objects)
    {
        if (entry.ClassId is not (49 or 102 or 114) || entry.Size > 4 * 1024 * 1024)
            continue;

        var data = asset.Read(entry);
        if (entry.ClassId == 102 && ReadString(data, 12) is { } meshText && !string.IsNullOrWhiteSpace(meshText))
        {
            var name = asset.GetGameObjectName(BitConverter.ToInt64(data, 4));
            Write(labels, new { file = asset.Name, id = entry.Id, name, script = "TextMesh", source = meshText });
            continue;
        }
        if (entry.ClassId == 49 && ReadString(data, 0) is { } title)
        {
            var source = ReadString(data, (4 + Utf8.GetByteCount(title) + 3) & ~3);
            if (!string.IsNullOrWhiteSpace(source))
                Write(candidates, new { file = asset.Name, id = entry.Id, field = "TextAsset", title, source });
            continue;
        }

        if (entry.ClassId != 114 || data.Length < 32)
            continue;
        int dependency = BitConverter.ToInt32(data, 16);
        long scriptId = BitConverter.ToInt64(data, 20);
        string scriptFile = dependency == 0 ? asset.Name :
            dependency <= asset.Externals.Count && dependency > 0 ? asset.Externals[dependency - 1] : "";
        scripts.TryGetValue((scriptFile, scriptId), out var script);
        if (script is null)
            continue;
        if (script is "Text" or "TextMeshPro" or "TextMeshProUGUI")
        {
            var gameObject = BitConverter.ToInt64(data, 4);
            var name = asset.GetGameObjectName(gameObject);
            string? source = null;
            if (script == "Text")
            {
                // In Unity 2020 uGUI Text, m_Text is the final aligned field.
                for (int index = 32; index + 4 < data.Length; index += 4)
                    if (ReadString(data, index) is { Length: > 0 } value &&
                        ((index + 4 + Utf8.GetByteCount(value) + 3) & ~3) == data.Length)
                        source = value;
            }
            if (!string.IsNullOrWhiteSpace(source))
                Write(labels, new { file = asset.Name, id = entry.Id, name, script, source });
        }
        if (script != "Text")
        {
            for (int index = 32; index + 4 < data.Length; index += 4)
            {
                if (ReadString(data, index) is not { Length: >= 2 } source ||
                    !source.Any(char.IsLetter) || !source.All(ch => !char.IsControl(ch) || ch is '\r' or '\n' or '\t'))
                    continue;
                Write(candidates, new { file = asset.Name, id = entry.Id, field = index, script, source });
                index += (Utf8.GetByteCount(source) + 3) & ~3;
            }
        }
    }
}

Console.WriteLine($"Scanned {files.Length} serialized files, {sceneNames.Length} scenes and {literalSize / 8} IL2CPP literals.");
return 0;

StreamWriter Create(string name) => new(Path.Combine(output, name), false, new UTF8Encoding(false));
void Write<T>(StreamWriter writer, T value) => writer.WriteLine(JsonSerializer.Serialize(value, json));
static string? ReadString(byte[] bytes, int offset) => SerializedFile.ReadString(bytes, offset);

sealed class SerializedFile : IDisposable
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly BinaryReader reader;
    private readonly long dataOffset;
    private readonly Dictionary<long, Entry> objects = new();
    public record Entry(long Id, long Offset, int Size, int ClassId);
    public string Name { get; }
    public List<string> Externals { get; } = new();
    public IEnumerable<Entry> Objects => objects.Values;

    public SerializedFile(string path)
    {
        Name = Path.GetFileName(path);
        reader = new BinaryReader(File.OpenRead(path));
        var header = reader.ReadBytes(48);
        if (BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(8)) != 22 || header[16] != 0)
            throw new InvalidDataException($"Unsupported Unity serialized file {Name}.");
        dataOffset = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(32));
        ReadCString();
        reader.ReadInt32();
        bool typeTree = reader.ReadBoolean();
        var types = new int[reader.ReadInt32()];
        for (int i = 0; i < types.Length; i++)
        {
            int classId = reader.ReadInt32();
            types[i] = classId;
            reader.BaseStream.Position += classId == 114 ? 35 : 19;
            if (!typeTree)
                continue;
            int nodes = reader.ReadInt32();
            int strings = reader.ReadInt32();
            reader.BaseStream.Position += nodes * 32L + strings;
            int dependencies = reader.ReadInt32();
            reader.BaseStream.Position += dependencies * 4L;
        }
        int objectCount = reader.ReadInt32();
        for (int i = 0; i < objectCount; i++)
        {
            Align();
            long id = reader.ReadInt64();
            long offset = reader.ReadInt64();
            int size = reader.ReadInt32();
            int type = reader.ReadInt32();
            objects.Add(id, new Entry(id, offset, size, types[type]));
        }
        int scriptCount = reader.ReadInt32();
        for (int i = 0; i < scriptCount; i++)
        {
            reader.ReadInt32();
            Align();
            reader.ReadInt64();
        }
        int externalCount = reader.ReadInt32();
        for (int i = 0; i < externalCount; i++)
        {
            ReadCString();
            reader.BaseStream.Position += 20;
            Externals.Add(Path.GetFileName(ReadCString().Replace('/', '\\')));
        }
    }

    public byte[] Read(Entry entry) => ReadPrefix(entry, entry.Size);

    public byte[] ReadPrefix(Entry entry, int size)
    {
        reader.BaseStream.Position = dataOffset + entry.Offset;
        return reader.ReadBytes(Math.Min(size, entry.Size));
    }

    public string? GetGameObjectName(long id)
    {
        if (!objects.TryGetValue(id, out var entry) || entry.ClassId != 1)
            return null;
        var data = ReadPrefix(entry, 4096);
        return data.Length < 8 ? null : ReadString(data, 8 + BitConverter.ToInt32(data) * 12);
    }

    internal static string? ReadString(byte[] bytes, int offset)
    {
        if (offset < 0 || offset > bytes.Length - 4)
            return null;
        int length = BitConverter.ToInt32(bytes, offset);
        if (length <= 0 || length > bytes.Length - offset - 4)
            return null;
        try { return Utf8.GetString(bytes, offset + 4, length); }
        catch (DecoderFallbackException) { return null; }
    }

    private void Align() => reader.BaseStream.Position = (reader.BaseStream.Position + 3) & ~3L;

    private string ReadCString()
    {
        var bytes = new List<byte>();
        byte value;
        while ((value = reader.ReadByte()) != 0)
            bytes.Add(value);
        return Utf8.GetString(bytes.ToArray());
    }

    public void Dispose() => reader.Dispose();
}
