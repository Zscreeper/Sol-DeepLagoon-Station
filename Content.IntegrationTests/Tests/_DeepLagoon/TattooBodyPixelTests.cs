using System.Text.Json;
using Content.Client._DeepLagoon.Tattoos;
using Content.Server._DeepLagoon.Tattoos;
using Content.Shared._DeepLagoon.Tattoos;
using Robust.Shared.Map;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests._DeepLagoon;

[TestFixture, NonParallelizable]
public sealed class TattooBodyPixelTests
{
    [Test]
    public async Task EditorExportsNativeFrameGridAndSavedDotCoversExactlyOneBodyPixel()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Destructive = true, InLobby = true });
        await pair.Client.WaitAssertion(() =>
        {
            var e = pair.Client.EntMan; var uid = e.SpawnEntity("MobHumanDummy", MapCoordinates.Nullspace);
            try
            {
                using var data = JsonDocument.Parse(new TattooEditorData().Build(uid, []).ToString());
                foreach (var part in data.RootElement.GetProperty("parts").EnumerateArray())
                foreach (var frame in part.GetProperty("frames").EnumerateArray())
                {
                    using var skin = Image.Load<Rgba32>(Convert.FromBase64String(frame.GetProperty("image").GetString()!.Split(',')[1]));
                    var width = frame.GetProperty("pixelWidth").GetInt32(); var height = frame.GetProperty("pixelHeight").GetInt32();
                    Assert.That(width, Is.EqualTo(skin.Width)); Assert.That(height, Is.EqualTo(skin.Height));
                    var recipe = JsonSerializer.Serialize(new[] { new { strokes = new[] { new {
                        color = "#2456ABFF", width = 1f / 256, pixel = true, points = new[] { new[] { .501f, .501f } },
                        grid = new { width, height, x = .5, y = .5, scale = 1, rotation = 0 }
                    } } } });
                    var tattoo = TattooArtworkRenderer.Render(new Tattoo(), recipe);
                    using var fullMask = new Image<Rgba32>(width, height, new Rgba32(255,255,255,255));
                    using var rendered = TattooRasterizer.Render(tattoo, false, fullMask);
                    var colored = 0;
                    for (var y = 0; y < rendered.Height; y++) for (var x = 0; x < rendered.Width; x++) if (rendered[x,y].A > 0) colored++;
                    Assert.That(colored, Is.EqualTo((rendered.Width / width) * (rendered.Height / height)), "One native skin cell must be painted after server baking and client placement");
                }
            }
            finally { e.DeleteEntity(uid); }
        });
        await pair.CleanReturnAsync();
    }
}
