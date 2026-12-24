using System.IO;
using System.Linq;
using Robust.Shared.Serialization;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Content.Server._DeepLagoon.Economy;

public sealed partial class PlayerTradeSystem
{
    // Virtual goods carry their contained graph, not physical connections to the seller or the surrounding world.
    // Apply this at both boundaries so already persisted listings/deliveries do not need a database rewrite.
    private static string PrepareTradeSnapshot(string snapshot)
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(snapshot));
        if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode root)
            throw new InvalidOperationException("invalid_snapshot");
        if (!RemoveExternalTradeLinks(root)) return snapshot;
        using var writer = new StringWriter();
        yaml.Save(new YamlMappingFix(new Emitter(writer)), false);
        return writer.ToString();
    }

    private static bool RemoveExternalTradeLinks(YamlMappingNode root)
    {
        if (!root.Children.TryGetValue("entities", out var groupsNode) || groupsNode is not YamlSequenceNode groups)
            return false;
        var entities = groups.Children.OfType<YamlMappingNode>()
            .Where(group => group.Children.TryGetValue("entities", out var node) && node is YamlSequenceNode)
            .SelectMany(group => ((YamlSequenceNode)group.Children["entities"]).Children.OfType<YamlMappingNode>()).ToArray();
        var ids = entities.Where(entity => entity.Children.ContainsKey("uid"))
            .Select(entity => entity.Children["uid"].ToString()).ToHashSet();
        bool Inside(YamlMappingNode node, string key) => node.Children.TryGetValue(key, out var value) &&
            value is YamlScalarNode scalar && scalar.Value != null && ids.Contains(scalar.Value);
        var changed = false;
        foreach (var entity in entities)
        {
            if (!entity.Children.TryGetValue("components", out var node) || node is not YamlSequenceNode components) continue;
            var maps = components.Children.OfType<YamlMappingNode>().ToArray();
            string Type(YamlMappingNode component) => component.Children.TryGetValue("type", out var type) ? type.ToString() : "";
            foreach (var component in maps.Where(component => Type(component) == "Joint"))
            {
                if (component.Children.TryGetValue("joints", out var jointsNode) && jointsNode is YamlMappingNode joints)
                {
                    foreach (var (key, value) in joints.Children.ToArray())
                        if (value is YamlMappingNode joint && (!Inside(joint, "bodyA") || !Inside(joint, "bodyB")))
                        { joints.Children.Remove(key); changed = true; }
                    if (joints.Children.Count == 0) component.Children.Remove("joints");
                }
                if (component.Children.ContainsKey("relay") && !Inside(component, "relay"))
                { component.Children.Remove("relay"); changed = true; }
                if (!component.Children.ContainsKey("joints") && !component.Children.ContainsKey("relay"))
                { components.Children.Remove(component); changed = true; }
            }
            foreach (var component in maps.Where(component => Type(component) == "Pullable"))
            {
                if (Inside(component, "puller") ||
                    !component.Children.ContainsKey("puller") && !component.Children.ContainsKey("pullJointId")) continue;
                // Match normal StopPull: restore the physics setting temporarily overridden during pulling.
                if (component.Children.TryGetValue("prevFixedRotation", out var rotation) &&
                    maps.FirstOrDefault(candidate => Type(candidate) == "Physics") is { } physics)
                    physics.Children["fixedRotation"] = rotation;
                component.Children.Remove("puller");
                component.Children.Remove("pullJointId");
                component.Children.Remove("prevFixedRotation");
                foreach (var moving in maps.Where(candidate => Type(candidate) == "PullMoving")) components.Children.Remove(moving);
                changed = true;
            }
        }
        return changed;
    }
}
