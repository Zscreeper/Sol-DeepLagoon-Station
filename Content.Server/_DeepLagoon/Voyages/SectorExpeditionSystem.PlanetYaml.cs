using System.IO;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Content.Server._DeepLagoon.Voyages;

public sealed partial class SectorExpeditionSystem
{
    // Walk the detached snapshot directly. Building a second YamlDocument keeps
    // both complete object graphs alive until the last entity has been written.
    internal static void WritePlanetYaml(TextWriter writer, MappingDataNode root)
    {
        var emitter = new Emitter(writer);
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart());
        EmitNode(emitter, root);
        emitter.Emit(new DocumentEnd(false));
        emitter.Emit(new StreamEnd());
    }

    private static void EmitNode(IEmitter emitter, DataNode node)
    {
        switch (node)
        {
            case MappingDataNode mapping:
                // Same explicit mapping tags as Robust.Shared.Serialization.YamlMappingFix.
                emitter.Emit(new MappingStart(AnchorName.Empty, mapping.Tag, false, MappingStyle.Any));
                foreach (var (key, value) in mapping)
                {
                    EmitScalar(emitter, mapping.GetKeyNode(key));
                    EmitNode(emitter, value);
                }
                emitter.Emit(new MappingEnd());
                break;
            case SequenceDataNode sequence:
                emitter.Emit(new SequenceStart(AnchorName.Empty, sequence.Tag, sequence.Tag == null, SequenceStyle.Any));
                foreach (var item in sequence)
                    EmitNode(emitter, item);
                emitter.Emit(new SequenceEnd());
                break;
            case ValueDataNode value:
                EmitScalar(emitter, value);
                break;
            default:
                throw new InvalidDataException($"Unsupported planet snapshot node: {node.GetType()}");
        }
    }

    private static void EmitScalar(IEmitter emitter, ValueDataNode value)
    {
        // Match ValueDataNode's conversion to YamlScalarNode, including the
        // distinction between a YAML null and the literal string "null".
        var quote = !value.IsNull && (ValueDataNode.IsNullLiteral(value.Value) || string.IsNullOrWhiteSpace(value.Value));
        emitter.Emit(new Scalar(AnchorName.Empty, value.Tag, value.IsNull ? "null" : value.Value,
            quote ? ScalarStyle.DoubleQuoted : ScalarStyle.Any, value.Tag == null, false));
    }
}
