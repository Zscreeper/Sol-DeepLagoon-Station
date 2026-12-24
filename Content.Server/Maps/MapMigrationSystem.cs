using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Robust.Server.GameObjects;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map.Events;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Utility;

namespace Content.Server.Maps;

/// <summary>
///     Performs basic map migration operations by listening for engine <see cref="MapLoaderSystem"/> events.
/// </summary>
public sealed partial class MapMigrationSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _protoMan = default!;
    [Dependency] private IResourceManager _resMan = default!;

    private static readonly string[] MigrationFiles = { "/migration.yml", "/nf_migration.yml", "/mono_migration.yml" }; // Monolith: custom migration file
    private readonly Dictionary<string, (byte[] Bytes, MappingDataNode? Mapping)> _parsedFiles = new();
    private readonly MemoryStream _fileBuffer = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BeforeEntityReadEvent>(OnBeforeReadEvent);

#if DEBUG
        if (!TryReadFiles(out var mappings)) // Frontier: TryReadFile<TryReadFiles
            return;

        // Verify that all of the entries map to valid entity prototypes.
        // Delta-V: use list of migrations
        foreach (var mapping in mappings)
        {
            foreach (var node in mapping.Values)
            {
                var newId = ((ValueDataNode)node).Value;
                if (!string.IsNullOrEmpty(newId) && newId != "null")
                    DebugTools.Assert(_protoMan.HasIndex<EntityPrototype>(newId), $"{newId} is not an entity prototype.");
            }
        }
        // End Delta-V
#endif
    }

    // Frontier: wrap single file reader
    private bool TryReadFiles([NotNullWhen(true)] out List<MappingDataNode>? mappings)
    {
        mappings = null;

        if (MigrationFiles.Count() <= 0)
            return false;

        foreach (var migrationFile in MigrationFiles)
        {
            if (!TryReadFile(migrationFile, out var mapping))
                continue;

            mappings = mappings ?? new List<MappingDataNode>();
            mappings.Add(mapping);
        }

        return mappings != null && mappings.Count > 0;
    }
    // End Frontier

    private bool TryReadFile(string migrationFile, [NotNullWhen(true)] out MappingDataNode? mappings) // Frontier: add migrationFile
    {
        mappings = null;
        var path = new ResPath(migrationFile); // Frontier: MigrationFile<migrationFile
        if (!_resMan.TryContentFileRead(path, out var stream))
            return false;

        using var resource = stream;
        lock (_parsedFiles)
        {
            // Region loads use the same event as ordinary maps. Resource overlays can
            // change between loads, even when the file name and length are identical.
            _fileBuffer.SetLength(0);
            resource.CopyTo(_fileBuffer);
            var bytes = _fileBuffer.GetBuffer().AsSpan(0, (int) _fileBuffer.Length);
            if (_parsedFiles.TryGetValue(migrationFile, out var cached) && bytes.SequenceEqual(cached.Bytes))
            {
                mappings = cached.Mapping;
                return mappings != null;
            }

            _fileBuffer.Position = 0;
            using var reader = new StreamReader(_fileBuffer, EncodingHelpers.UTF8, leaveOpen: true);
            var document = DataNodeParser.ParseYamlStream(reader).FirstOrDefault();
            mappings = document == null ? null : (MappingDataNode) document.Root;
            _parsedFiles[migrationFile] = (bytes.ToArray(), mappings);
            return mappings != null;
        }
    }

    private void OnBeforeReadEvent(BeforeEntityReadEvent ev)
    {
        if (!TryReadFiles(out var mappings))
            return;

        // Delta-V: apply a set of mappings
        foreach (var mapping in mappings)
        {
            foreach (var (key, value) in mapping)
            {
                if (value is not ValueDataNode valueNode)
                    continue;

                if (string.IsNullOrWhiteSpace(valueNode.Value) || valueNode.Value == "null")
                    ev.DeletedPrototypes.Add(key);
                else
                    ev.RenamedPrototypes.Add(key, valueNode.Value);
            }
        }
        // End Delta-V
    }
}
