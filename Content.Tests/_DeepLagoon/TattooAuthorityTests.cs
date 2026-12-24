using System;
using System.IO;
using System.Reflection;
using Content.Server._DeepLagoon.Tattoos;
using Content.Shared._DeepLagoon.Tattoos;
using NUnit.Framework;
using Robust.Shared.Network;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests._DeepLagoon;

[TestFixture]
public sealed class TattooAuthorityTests
{
    [TestCase(32, 1, 0, false, 64)]
    [TestCase(64, 1, 0, false, 16)]
    [TestCase(32, .5, 90, true, 256)]
    public void BodyPixelBrushUsesSpriteCellsAndPlacement(int grid, double scale, int rotation, bool mirrored, int expectedPixels)
    {
        var recipe = System.Text.Json.JsonSerializer.Serialize(new[] { new { strokes = new[] { new {
            color = "#2456ABFF", width = 1f / 256, pixel = true, points = new[] { new[] { .501f, .501f } },
            grid = new { width = grid, height = grid, x = .5, y = .5, scale, rotation, mirrored }
        } } } });
        var result = TattooArtworkRenderer.Render(new Tattoo(), recipe);
        using var bitmap = Image.Load<Rgba32>(Convert.FromBase64String(result.NormalBitmap));
        var count = 0;
        for (var y = 0; y < 256; y++) for (var x = 0; x < 256; x++)
        {
            Assert.That(bitmap[x,y].A, Is.EqualTo(0).Or.EqualTo(255));
            if (bitmap[x,y].A > 0) count++;
        }
        Assert.That(count, Is.EqualTo(expectedPixels), "One body pixel occupies several artwork texels, not one texel");
    }

    [TestCase(0, 1)]
    [TestCase(257, 1)]
    [TestCase(32, 0)]
    public void InvalidBodyPixelGridsAreRejected(int width, int height)
    {
        var recipe = System.Text.Json.JsonSerializer.Serialize(new[] { new { strokes = new[] { new {
            color = "#FFFFFFFF", width = 1f / 256, pixel = true, points = new[] { new[] { .5f, .5f } }, grid = new { width, height }
        } } } });
        Assert.Throws<InvalidDataException>(() => TattooArtworkRenderer.Render(new Tattoo(), recipe));
    }
    [Test]
    public void PenRecolorsUntrustedPaletteAndGlowWithoutChangingPlacementOrCoverage()
    {
        var source = new Tattoo { NormalBitmap = TattooTests.Bitmap(), GlowBitmap = TattooTests.Bitmap(true), X = .3f, Rotation = 42f };
        var colored = TattooArtworkRenderer.ColorPenDrawing(source, "#2456ABFF");
        using var bitmap = Image.Load<Rgba32>(Convert.FromBase64String(colored.NormalBitmap));
        Assert.Multiple(() => {
            Assert.That(colored.GlowBitmap, Is.Empty);
            Assert.That(bitmap[40,100], Is.EqualTo(new Rgba32(0x24,0x56,0xAB,255)));
            Assert.That(bitmap[0,0].A, Is.Zero);
            Assert.That(colored.X, Is.EqualTo(source.X)); Assert.That(colored.Rotation, Is.EqualTo(source.Rotation));
            Assert.That(colored.IsValid(), Is.True); Assert.That(source.GlowBitmap, Is.Not.Empty);
        });
    }
    private static TattooArtworkSystem Authority(TattooArtworkProof proof)
    {
        var system = new TattooArtworkSystem();
        typeof(TattooArtworkSystem).GetField("_proof", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(system, proof);
        return system;
    }
    [Test]
    public void ServerRejectsForgedCrossAccountAndChangedBitmapsEvenWhenClientCallsThemNative()
    {
        var proof = new TattooArtworkProof(new byte[32]); var server = Authority(proof);
        var owner = new NetUserId(Guid.NewGuid()); var other = new NetUserId(Guid.NewGuid());
        var raw = new Tattoo { NormalBitmap = TattooTests.Bitmap(), ArtworkProof = Guid.NewGuid().ToString("N") + ":" + new string('0', 64) };
        Assert.That(server.Accept(owner, raw, []), Is.False);
        raw.ArtworkProof = proof.Sign(owner.UserId, raw);
        Assert.That(server.Accept(owner, raw, []), Is.True);
        Assert.That(server.Accept(other, raw, []), Is.False);
        var transformed = raw.Clone(); transformed.Id = Guid.NewGuid().ToString("N"); transformed.Scale = .2f;
        Assert.That(server.Accept(owner, transformed, []), Is.True, "Own signed exports and placement remain free after supporter expiry");
        transformed.NormalBitmap = TattooTests.Bitmap(true);
        Assert.That(server.Accept(owner, transformed, []), Is.False);
        Assert.That(new TattooArtworkProof(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).Verify(owner.UserId, raw), Is.False);
    }
    [Test]
    public void GrandfatheringOnlyAcceptsTheStoredInkAndFreeVectorDrawing()
    {
        var server = Authority(new TattooArtworkProof(new byte[32])); var user = new NetUserId(Guid.NewGuid());
        var existing = new Tattoo { NormalBitmap = TattooTests.Bitmap() };
        var moved = existing.Clone(); moved.X = .7f;
        Assert.That(server.Accept(user, moved, [existing]), Is.True);
        moved.GlowBitmap = TattooTests.Bitmap(true);
        Assert.That(server.Accept(user, moved, [existing]), Is.False);
        Assert.That(server.Accept(user, TattooTests.Drawing(), []), Is.True);
    }
    [Test]
    public void ServerRendersBothInkChannelsAndEraserFromOperations()
    {
        var recipe = """
            [{"strokes":[
              {"color":"#FF0000FF","width":0.1,"points":[[0.25,0.5],[0.75,0.5]]},
              {"color":"#00FF00FF","width":0.1,"glow":true,"points":[[0.5,0.25],[0.5,0.75]]},
              {"color":"#000000FF","width":0.2,"erase":true,"points":[[0.5,0.5]]}
            ]}]
            """;
        var result = TattooArtworkRenderer.Render(new Tattoo(), recipe);
        using var normal = Image.Load<Rgba32>(Convert.FromBase64String(result.NormalBitmap));
        using var glow = Image.Load<Rgba32>(Convert.FromBase64String(result.GlowBitmap));
        Assert.Multiple(() => {
            Assert.That(normal[80,128].R, Is.EqualTo(255)); Assert.That(glow[80,128].A, Is.Zero);
            Assert.That(glow[128,80].G, Is.EqualTo(255)); Assert.That(normal[128,80].A, Is.Zero);
            Assert.That(normal[128,128].A, Is.Zero); Assert.That(glow[128,128].A, Is.Zero);
            Assert.That(result.Strokes, Is.Empty); Assert.That(result.IsValid(), Is.True);
        });
    }
    [TestCase("[{\"opacity\":2}]")]
    [TestCase("[{\"strokes\":[{\"color\":\"#FFFFFFFF\",\"width\":0.1,\"points\":[[20,0]]}]}]")]
    [TestCase("[{\"useBase\":true},{\"useBase\":true}]")]
    [TestCase("[{\"strokes\":null}]")]
    public void InvalidDrawingOperationsCannotReachTheRasterLoop(string recipe)
        => Assert.Catch(() => TattooArtworkRenderer.Render(new Tattoo(), recipe));
    [Test]
    public void PixelStrokesStayOnThePixelGridAfterBakingAndEraseBothChannels()
    {
        var recipe = """
            [{"strokes":[
              {"color":"#FF0000FF","width":0.00390625,"pixel":true,"points":[[0.25,0.25],[0.265625,0.265625]]},
              {"color":"#00FF00FF","width":0.00390625,"pixel":true,"glow":true,"points":[[0.5,0.5]]},
              {"color":"#FFFFFFFF","width":0.00390625,"pixel":true,"erase":true,"points":[[0.2578125,0.2578125]]},
              {"color":"#FFFFFFFF","width":0.00390625,"pixel":true,"points":[[1,1]]}
            ]}]
            """;
        var result = TattooArtworkRenderer.Render(new Tattoo(), recipe);
        using var normal = Image.Load<Rgba32>(Convert.FromBase64String(result.NormalBitmap));
        using var glow = Image.Load<Rgba32>(Convert.FromBase64String(result.GlowBitmap));
        var count = 0;
        for (var y = 0; y < 256; y++) for (var x = 0; x < 256; x++)
        {
            Assert.That(normal[x,y].A, Is.EqualTo(0).Or.EqualTo(255), "Pixel edges must not be antialiased");
            if (normal[x,y].A != 0) count++;
        }
        Assert.Multiple(() => {
            Assert.That(count, Is.EqualTo(5), "Four diagonal pixels plus the bottom-right endpoint");
            Assert.That(normal[64,64].R, Is.EqualTo(255));
            Assert.That(normal[65,64].A, Is.Zero);
            Assert.That(normal[66,66].A, Is.Zero);
            Assert.That(normal[255,255].A, Is.EqualTo(255));
            Assert.That(glow[128,128].G, Is.EqualTo(255));
            Assert.That(normal[128,128].A, Is.Zero);
        });
        var erased = TattooArtworkRenderer.Render(result, """
            [{"useBase":true,"strokes":[{"color":"#FFFFFFFF","width":0.00390625,"pixel":true,"erase":true,"points":[[0.5,0.5]]}]}]
            """);
        Assert.That(erased.GlowBitmap, Is.Empty);
    }
    [TestCase(false)]
    [TestCase(true)]
    public void WorkAndPayloadBudgetsBoundAdversarialRecipes(bool pixel)
    {
        Assert.Throws<InvalidDataException>(() => TattooArtworkRenderer.Render(new Tattoo(), new string(' ', 240001)));
        var stroke = "{\"color\":\"#FFFFFFFF\",\"width\":0.2,\"pixel\":" + (pixel ? "true" : "false") + ",\"points\":[[0,0],[1,1]]}";
        var recipe = "[{\"strokes\":[" + string.Join(",", System.Linq.Enumerable.Repeat(stroke, 200)) + "]}]";
        Assert.Throws<InvalidDataException>(() => TattooArtworkRenderer.Render(new Tattoo(), recipe));
    }
}
