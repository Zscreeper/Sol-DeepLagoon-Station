using System;
using System.Linq;
using System.Text;
using Content.Client._DeepLagoon.DigitalCamera;
using Content.Shared._DeepLagoon.DigitalCamera;
using NUnit.Framework;

namespace Content.Tests._DeepLagoon.DigitalCamera;

[TestFixture]
public sealed class LagoonNoteBridgeTests
{
    [Test]
    public void MaximumUnicodeNoteUsesOnlyCancelledNavigation()
    {
        var title = string.Concat(Enumerable.Repeat("📝", LagoonNoteLimits.MaxTitleChars));
        const string tail = "\n\t</script>";
        var body = new string('\u0800', LagoonNoteLimits.MaxBodyChars - tail.Length) + tail;
        var payload = $"12.1.save.3.{Encode(title)}.{Encode(body)}";
        var bridge = new CameraBridge();
        var url = CameraBridge.NoteUpload + payload;

        Assert.That(body, Has.Length.EqualTo(LagoonNoteLimits.MaxBodyChars));
        Assert.That(CameraBridge.IsLocalRequest("GET", false, false, CameraBridge.Origin, url), Is.False);
        Assert.That(bridge.Enqueue(CameraBridge.NoteCommandPrefix + payload), Is.False);
        bridge.InterceptUpload(url);
        Assert.That(bridge.Next(), Is.EqualTo(CameraBridge.NoteCommandPrefix + payload));

        var request = DigitalCameraBoundUserInterface.ReadNoteCommand(payload, out var requestId);
        Assert.That(request, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(requestId, Is.EqualTo(12));
            Assert.That(request.Action, Is.EqualTo(LagoonNoteAction.Save));
            Assert.That(request.Id, Is.EqualTo(3));
            Assert.That(request.Title, Is.EqualTo(title));
            Assert.That(request.Body, Is.EqualTo(body));
        });
    }

    [TestCase("1.1.save.3._w.")]
    [TestCase("1.1.save.3.YQ=.Yg")]
    [TestCase("1.1.read.3.YQ.Yg")]
    [TestCase("1.1.create.3.YQ.Yg")]
    [TestCase("1.1.create.0.Cg.Yg")]
    [TestCase("1.1.create.0..Yg")]
    [TestCase("1.1.save.3.YQ.AA")]
    [TestCase("1.1.delete.0..")]
    public void RejectsMalformedNoteTransactions(string payload)
        => Assert.That(DigitalCameraBoundUserInterface.ReadNoteCommand(payload, out _), Is.Null);

    [Test]
    public void RejectsOversizeNoteNavigation()
    {
        var bridge = new CameraBridge();
        bridge.InterceptUpload(CameraBridge.NoteUpload + new string('A', CameraBridge.NotePayloadLimit + 1));
        Assert.That(bridge.Next(), Is.Null);

        var body = new string('a', LagoonNoteLimits.MaxBodyChars + 1);
        Assert.That(DigitalCameraBoundUserInterface.ReadNoteCommand($"1.1.save.3.YQ.{Encode(body)}", out _), Is.Null);
        Assert.That(LagoonNoteLimits.IsValidBody("\udc00"), Is.False);
        Assert.That(LagoonNoteLimits.IsValidBody("\tfirst\nsecond\r\nthird📝"), Is.True);
    }

    private static string Encode(string value)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
