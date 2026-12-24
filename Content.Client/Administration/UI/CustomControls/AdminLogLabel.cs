using Content.Shared.Administration.Logs;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Administration.UI.CustomControls;

public sealed class AdminLogLabel : RichTextLabel
{
    public AdminLogLabel(ref SharedAdminLog log, HSeparator separator)
    {
        Log = log;
        Separator = separator;

        SetMessage($"{FormatTime(log.Date)}: {log.Message}");
        OnVisibilityChanged += VisibilityChanged;
    }

    // The database and the review link use UTC even when the serializer drops DateTime.Kind.
    internal static string FormatTime(DateTime utc) =>
        utc.AddHours(3).ToString("dd.MM.yyyy HH:mm:ss 'МСК'", System.Globalization.CultureInfo.InvariantCulture);

    public SharedAdminLog Log { get; }

    public HSeparator Separator { get; }

    private void VisibilityChanged(Control control)
    {
        Separator.Visible = Visible;
    }

    [Obsolete("Controls should only be removed from UI tree instead of being disposed")]
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        OnVisibilityChanged -= VisibilityChanged;
    }
}
