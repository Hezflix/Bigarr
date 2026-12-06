using System.Text;

namespace Bigarr.Api.Features.Library.Semantic;

/// <summary>
/// The vectors on disk, next to the model, so a restart does not read the whole library again. A cache: a file that
/// does not read back (another model, another version, cut short) is ignored and the next pass rebuilds it.
/// </summary>
public static class SemanticIndexStore
{
    private const int Magic = 0x49534742; // "BGSI"
    private const int Version = 1;

    public static void Save(string path, string modelId, IReadOnlyCollection<SemanticEntry> entries)
    {
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new BinaryWriter(stream, Encoding.UTF8))
        {
            var dimensions = entries.FirstOrDefault()?.Vector.Length ?? 0;
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(modelId);
            writer.Write(dimensions);
            writer.Write(entries.Count);
            foreach (var entry in entries)
            {
                writer.Write((byte)entry.Key.Kind);
                writer.Write(entry.Key.Id);
                writer.Write(entry.Hash);
                foreach (var x in entry.Vector)
                {
                    writer.Write(x);
                }
            }
        }

        File.Move(temp, path, overwrite: true);
    }

    public static SemanticEntry[] Load(string path, string modelId)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            if (reader.ReadInt32() != Magic || reader.ReadInt32() != Version || reader.ReadString() != modelId)
            {
                return [];
            }

            var dimensions = reader.ReadInt32();
            var count = reader.ReadInt32();
            if (dimensions is <= 0 or > 4096 || count < 0)
            {
                return [];
            }

            var entries = new SemanticEntry[count];
            for (var i = 0; i < count; i++)
            {
                var kind = (LibraryItemKind)reader.ReadByte();
                var id = reader.ReadInt32();
                var hash = reader.ReadUInt64();
                var vector = new float[dimensions];
                for (var d = 0; d < dimensions; d++)
                {
                    vector[d] = reader.ReadSingle();
                }

                entries[i] = new SemanticEntry(new SemanticKey(kind, id), hash, vector);
            }

            return entries;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
        {
            return [];
        }
    }
}
