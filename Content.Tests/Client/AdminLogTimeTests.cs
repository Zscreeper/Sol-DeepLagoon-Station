using System;
using Content.Client.Administration.UI.CustomControls;
using NUnit.Framework;

namespace Content.Tests.Client;

[TestFixture]
public sealed class AdminLogTimeTests
{
    [TestCase(DateTimeKind.Utc)]
    [TestCase(DateTimeKind.Unspecified)]
    public void MoscowTimeRollsOverWithoutChangingLogTime(DateTimeKind kind)
    {
        var date = new DateTime(2026, 12, 31, 21, 05, 09, kind);
        Assert.That(AdminLogLabel.FormatTime(date), Is.EqualTo("01.01.2027 00:05:09 МСК"));
    }
}
