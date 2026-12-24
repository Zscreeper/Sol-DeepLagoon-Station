using System.Linq;
using Content.Server._DeepLagoon.BodyCustomization;
using Content.Shared._DeepLagoon.BodyCustomization;
using Content.Shared._DeepLagoon.InteractionPanel;
using Content.Shared.Humanoid;
using Robust.Shared.Player;
using Content.Server.Preferences.Managers;
using Content.Server._NF.CryoSleep;
using Content.Shared.Preferences;
using Content.Shared.DetailExaminable;
using Content.Shared.Database;
using Robust.Shared.Network;

namespace Content.Server._DeepLagoon.InteractionPanel;

public sealed partial class InteractionPanelSystem
{
    [Dependency] private IServerPreferencesManager _characterPreferences = default!;
    private readonly HashSet<NetUserId> _settingsBusy = new();

    private void SendBodyState(EntityUid user)
    {
        if (!_panels.TryGetValue(user, out var panel) || panel.Session.AttachedEntity != user) return;
        var features = TryComp<HumanoidAppearanceComponent>(user, out var humanoid)
            ? BodyCustomizationCatalog.Sanitize(humanoid.BodyFeatures).ToArray() : [];
        var profile = Comp<InteractionPanelPreferencesComponent>(user).Profile;
        foreach (var part in BodyCustomizationCatalog.Order.Where(BodyCustomizationCatalog.CanResize))
            if (!features.Any(f => f.Part == part)) features = features.Append(BodyCustomizationCatalog.Default(part)).ToArray();
        foreach (var feature in features)
        {
            var saved = profile.Appearance.BodyFeatures.FirstOrDefault(f => f.Part == feature.Part);
            feature.MinimumSize = saved?.MinimumSize ?? 1;
            feature.MaximumSize = saved?.MaximumSize ?? int.MaxValue;
        }
        RaiseNetworkEvent(new InteractionPanelBodyStateEvent(features, profile.ArousalPreferences.ChemicalSizeChanges,
            profile.ERPConsent, profile.NonConConsent, profile.VoreConsent, _settingsBusy.Contains(panel.Session.UserId)), panel.Session);
    }

    private void OnBodyVisibility(InteractionPanelBodyVisibilityEvent args, EntitySessionEventArgs session)
    {
        OnSetting(new InteractionPanelSettingEvent("visibility", args.Part, args.Visibility), session);
    }

    private async void OnSetting(InteractionPanelSettingEvent args, EntitySessionEventArgs ev)
    {
        // Settings always belong to the attached character, even in someone else's panel.
        var session = ev.SenderSession;
        if (session.AttachedEntity is not { } user || !_panels.TryGetValue(user, out var panel)
            || !Exists(panel.Target) || !ValidPanel(user, session, GetNetEntity(panel.Target))
            || !TryComp<InteractionPanelPreferencesComponent>(user, out var preferences)) return;
        var body = EntityManager.System<BodyCustomizationSystem>();
        if (args.Operation == "size")
        {
            body.ApplySizeSettings(user, args.Part, args.Value);
            SendBodyState(user);
            return;
        }
        var profile = preferences.Profile;
        var persistent = false;
        if (EntityManager.System<CryoSleepSystem>().TryGetBodyCharacterSlot(user, session.UserId, out var slot)
            && _characterPreferences.TryGetCachedPreferences(session.UserId, out var saved)
            && saved.Characters.TryGetValue(slot, out var character) && character is HumanoidCharacterProfile storedProfile)
        {
            profile = storedProfile;
            persistent = true;
        }
        if (!_settingsBusy.Add(session.UserId))
        {
            Status(user, "dl-interaction-panel-library-busy");
            SendBodyState(user);
            return;
        }
        try
        {
            var previousLive = preferences.Profile;
            var live = preferences.Profile;
            if (args.Operation == "consent" && int.TryParse(args.Part, out var category) && category is >= 0 and <= 2
                && args.Value is >= 0 and <= 2)
            {
                profile = profile.WithInteractionPanelConsent((InteractionPanelCategory) category, (InteractionPanelConsent) args.Value);
                live = live.WithInteractionPanelConsent((InteractionPanelCategory) category, (InteractionPanelConsent) args.Value);
                Stop(user);
            }
            else if (args.Operation == "chemical" && args.Value is 0 or 1)
            {
                profile = profile.WithArousalPreferences(profile.ArousalPreferences with { ChemicalSizeChanges = args.Value == 1 });
                live = live.WithArousalPreferences(live.ArousalPreferences with { ChemicalSizeChanges = args.Value == 1 });
            }
            else if (args.Operation is "minimum" or "maximum" or "visibility"
                && BodyCustomizationCatalog.Names.ContainsKey(args.Part) && args.Part != "womb")
            {
                var appearance = profile.Appearance.Clone();
                var feature = appearance.BodyFeatures.FirstOrDefault(f => f.Part == args.Part);
                if (feature == null) { feature = BodyCustomizationCatalog.Default(args.Part); appearance.BodyFeatures.Add(feature); }
                if (args.Operation == "visibility")
                {
                    if (args.Value is < 0 or > 2) return;
                    feature.Visibility = args.Value;
                }
                else
                {
                    if (!BodyCustomizationCatalog.CanResize(args.Part)) return;
                    var current = Comp<HumanoidAppearanceComponent>(user).BodyFeatures.FirstOrDefault(f => f.Part == args.Part) ?? feature;
                    var count = BodyCustomizationCatalog.Sizes(args.Part, current.Shape).Length;
                    var value = Math.Clamp(args.Value, 1, count);
                    var (minimum, maximum) = BodyCustomizationCatalog.SizeBounds(feature);
                    if (args.Operation == "minimum") { feature.MinimumSize = value; feature.MaximumSize = Math.Max(value, maximum); }
                    else { feature.MaximumSize = value; feature.MinimumSize = Math.Min(value, minimum); }
                }
                profile = profile.WithCharacterAppearance(appearance);
                var liveAppearance = live.Appearance.Clone();
                liveAppearance.BodyFeatures.RemoveAll(f => f.Part == args.Part);
                liveAppearance.BodyFeatures.Add(feature.Clone());
                live = live.WithCharacterAppearance(liveAppearance);
            }
            else return;

            preferences.Profile = live;
            if (args.Operation == "consent")
            {
                var consentCategory = (InteractionPanelCategory)int.Parse(args.Part);
                var before = previousLive.GetInteractionPanelConsent(consentCategory);
                var after = live.GetInteractionPanelConsent(consentCategory);
                if (before != after)
                    _adminLog.Add(LogType.Chat, LogImpact.Low,
                        $"InteractionPanelConsent changed by {session:Player} ({session.UserId}, {session.Name}) for {ToPrettyString(user)}: category={consentCategory}; before={before}; after={after}; source=interaction panel");
            }
            if (args.Operation == "consent" && TryComp<DetailExaminableComponent>(user, out var details))
            {
                details.Erp = (byte)live.ERPConsent;
                details.NonCon = (byte)live.NonConConsent;
                details.Vore = (byte)live.VoreConsent;
                Dirty(user, details);
            }
            if (args.Operation == "visibility") body.SetVisibility(user, args.Part, args.Value);
            body.ApplySizeSettings(user);
            RefreshAvailability(user);
            SendLibrary(session);
            SendBodyState(user);
            if (persistent)
            {
                await _characterPreferences.SetProfile(session.UserId, slot, profile);
                if (session.Status != Robust.Shared.Enums.SessionStatus.Disconnected)
                    _characterPreferences.SendPreferences(session);
            }
            Status(user, persistent ? "dl-interaction-panel-settings-saved" : "dl-interaction-panel-settings-no-profile");
        }
        catch (Exception exception)
        {
            Log.Error($"Interaction settings save failed: {exception}");
            Status(user, "dl-interaction-panel-library-error");
        }
        finally
        {
            _settingsBusy.Remove(session.UserId);
            SendBodyState(user);
        }
    }

    private void OnBodyChanged(EntityUid uid, HumanoidAppearanceComponent component, ref BodyCustomizationChangedEvent args)
    {
        SendBodyState(uid);
        RefreshAvailability(uid);
    }
}
