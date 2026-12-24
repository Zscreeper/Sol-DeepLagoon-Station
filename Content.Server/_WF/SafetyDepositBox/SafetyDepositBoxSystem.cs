using Content.Shared._DeepLagoon.Reconstruction;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using Content.Server.Administration.Logs;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Server.Hands.Systems;
using Content.Server.Popups;
using Content.Server.Power.Components;
using Content.Server.Preferences.Managers;
using Content.Server._DeepLagoon.DigitalCamera;
using Content.Server._NF.Bank;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Construction;
using Content.Shared.GameTicking;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Database;
using Content.Shared.Item;
using Content.Shared.Labels.Components;
using Content.Shared.Labels.EntitySystems;
using Content.Shared.PowerCell.Components;
using Content.Shared.PowerCell;
using Content.Shared.Preferences;
using Content.Shared.Stacks;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Storage;
using Content.Shared.Whitelist;
using Content.Shared._DeepLagoon.DigitalCamera;
using Content.Shared._NF.Bank.Components;
using Content.Shared._WF.SafetyDepositBox.BUI;
using Content.Shared._WF.SafetyDepositBox.Components;
using Content.Shared._WF.SafetyDepositBox.Events;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._WF.SafetyDepositBox;

public sealed partial class SafetyDepositBoxSystem : EntitySystem
{
    [Dependency] private SharedReconstructionSystem _trace = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private BankSystem _bankSystem = default!;
    [Dependency] private UserInterfaceSystem _uiSystem = default!;
    [Dependency] private IAdminLogManager _adminLogger = default!;
    [Dependency] private HandsSystem _hands = default!;
    [Dependency] private TransformSystem _transform = default!;
    [Dependency] private IServerDbManager _dbManager = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private ItemSlotsSystem _itemSlots = default!;
    [Dependency] private SharedLabelSystem _label = default!; // Wicce: LabelSystem -> SharedLabelSystem
    [Dependency] private IServerPreferencesManager _prefsManager = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private IComponentFactory _componentFactory = default!;
    [Dependency] private DigitalCameraSystem _devices = default!;
    [Dependency] private MapLoaderSystem _loader = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private SharedItemSystem _items = default!;

    // The box GUID scopes the row keys to the exact committed deposit in this round.
    private readonly Dictionary<Guid, (EntityUid Entity, long Link, Dictionary<int, int> Originals)> _storedBoxes = new();
    private readonly record struct RestoredItem(int RowId, EntityUid Entity, int MergedCount = 0);
    // Bound transient binary buffers when several terminals withdraw full laptops together.
    private readonly SemaphoreSlim _mediaReads = new(1, 1);
    private readonly HashSet<Guid> _pendingBoxes = new();
    private readonly HashSet<EntityUid> _savingBoxes = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _storedBoxes.Clear());
        SubscribeLocalEvent<SafetyDepositConsoleComponent, ComponentInit>(OnConsoleInit);
        SubscribeLocalEvent<SafetyDepositConsoleComponent, BoundUIOpenedEvent>(OnUIOpen);
        SubscribeLocalEvent<SafetyDepositConsoleComponent, SafetyDepositPurchaseMessage>(OnPurchase);
        SubscribeLocalEvent<SafetyDepositConsoleComponent, SafetyDepositDepositMessage>(OnDeposit);
        SubscribeLocalEvent<SafetyDepositConsoleComponent, SafetyDepositWithdrawMessage>(OnWithdraw);
        SubscribeLocalEvent<SafetyDepositConsoleComponent, SafetyDepositReclaimMessage>(OnReclaim);
        SubscribeLocalEvent<SafetyDepositConsoleComponent, EntInsertedIntoContainerMessage>(OnSlotChanged);
        SubscribeLocalEvent<SafetyDepositConsoleComponent, EntRemovedFromContainerMessage>(OnSlotChanged);
        SubscribeLocalEvent<SafetyDepositBoxComponent, ContainerIsInsertingAttemptEvent>(OnBoxInsertAttempt);
        SubscribeLocalEvent<SafetyDepositBoxComponent, ContainerIsRemovingAttemptEvent>(OnBoxRemoveAttempt);
        SubscribeLocalEvent<SafetyDepositBoxComponent, StorageInteractAttemptEvent>(OnBoxStorageInteractAttempt);
        SubscribeLocalEvent<ItemSlotsComponent, ItemSlotInsertAttemptEvent>(OnItemSlotInsert);
        SubscribeLocalEvent<ItemSlotsComponent, ItemSlotEjectAttemptEvent>(OnItemSlotEject);
        SubscribeLocalEvent<ItemComponent, ConstructionInteractDoAfterEvent>(OnConstructionInteractDoAfter);
    }

    private void OnItemSlotEject(Entity<ItemSlotsComponent> ent, ref ItemSlotEjectAttemptEvent args)
    {
        if (_savingBoxes.Count > 0 && TryFindDepositBox(args.SlotEntity, out var box) && _savingBoxes.Contains(box))
            args.Cancelled = true;
    }

    // Ordinary power cells have an injectable battery reservoir. Only waive
    // this single blacklist entry for a clean cell in an actual device slot.
    private bool IsCleanDeviceCell(EntityUid device, EntityUid cell, ItemSlot? incoming)
    {
        if (!HasComp<DigitalCameraComponent>(device) && !HasComp<LagoonLaptopComponent>(device) ||
            !HasComp<PowerCellComponent>(cell) || TryComp<RiggableComponent>(cell, out var rig) && rig.IsRigged ||
            !TryComp<PowerCellSlotComponent>(device, out var power) ||
            !_itemSlots.TryGetSlot(device, power.CellSlotId, out var slot) ||
            (incoming == null ? slot.Item != cell : slot != incoming))
            return false;

        var found = false;
        foreach (var (name, solution) in _solutions.EnumerateSolutions((cell, null)))
        {
            if (name != "battery" || solution.Comp.Solution.Volume != 0)
                return false;
            found = true;
        }

        return found;
    }

    private bool CanDepositItem(EntityUid item, EntityUid box, EntityUid parent, ItemSlot? incoming = null)
    {
        if (!TryComp<StorageComponent>(box, out var storage) || !TryComp<ItemComponent>(item, out var itemComp))
            return false;
        if (_whitelist.IsWhitelistFail(storage.Whitelist, item))
            return false;
        var blacklist = storage.Blacklist;
        if (blacklist != null && _whitelist.IsBlacklistPass(blacklist, item))
        {
            if (!IsCleanDeviceCell(parent, item, incoming) || blacklist.RequireAll ||
                _whitelist.IsBlacklistPass(new EntityWhitelist
                {
                    Tags = blacklist.Tags,
                    MindRoles = blacklist.MindRoles,
                    Sizes = blacklist.Sizes,
                    Components = blacklist.Components?.Where(c => c != "SolutionContainerManager").ToArray(),
                }, item))
                return false;
        }
        var maxSize = _storage.GetMaxItemSize((box, storage));
        return _items.GetSizePrototype(itemComp.Size) <= maxSize
            && (!TryComp<StorageComponent>(item, out var nested) || _storage.GetMaxItemSize((item, nested)) < maxSize);
    }

    private bool CanInsertContents(EntityUid item, EntityUid box)
    {
        var children = Transform(item).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (HasComp<ItemComponent>(child) && !CanDepositItem(child, box, item)
                || !CanInsertContents(child, box))
                return false;
        }
        return true;
    }

    private bool TryFindDepositBox(EntityUid item, out EntityUid box)
    {
        var current = item;
        while (_container.TryGetContainingContainer(current, out var container))
        {
            current = container.Owner;
            if (HasComp<SafetyDepositBoxComponent>(current))
            {
                box = current;
                return true;
            }
        }
        box = default;
        return false;
    }

    private void OnBoxInsertAttempt(Entity<SafetyDepositBoxComponent> ent, ref ContainerIsInsertingAttemptEvent args)
    {
        if (_savingBoxes.Contains(ent.Owner) || !CanInsertContents(args.EntityUid, ent))
            args.Cancel();
    }

    private void OnBoxRemoveAttempt(Entity<SafetyDepositBoxComponent> ent, ref ContainerIsRemovingAttemptEvent args)
    {
        if (_savingBoxes.Contains(ent.Owner))
            args.Cancel();
    }

    private void OnBoxStorageInteractAttempt(Entity<SafetyDepositBoxComponent> ent, ref StorageInteractAttemptEvent args)
    {
        if (_savingBoxes.Contains(ent.Owner))
            args.Cancelled = true;
    }

    private void OnItemSlotInsert(Entity<ItemSlotsComponent> ent, ref ItemSlotInsertAttemptEvent args)
    {
        if (!TryFindDepositBox(args.SlotEntity, out var box))
            return;
        if (_savingBoxes.Contains(box) || !CanDepositItem(args.Item, box, args.SlotEntity, args.Slot)
            || !CanInsertContents(args.Item, box))
        {
            args.Cancelled = true;
            if (args.User is { } user)
                _popup.PopupEntity(Loc.GetString("safety-deposit-invalid-contents"), user);
        }
    }

    private void OnConstructionInteractDoAfter(Entity<ItemComponent> ent, ref ConstructionInteractDoAfterEvent args)
    {
        if (TryFindDepositBox(ent, out var box))
            _transform.DropNextTo(ent.Owner, box);
    }

    private void OnConsoleInit(EntityUid uid, SafetyDepositConsoleComponent component, ComponentInit args)
    {
        _itemSlots.AddItemSlot(uid, SafetyDepositConsoleComponent.BoxSlotId, component.BoxSlot);
    }

    private void OnUIOpen(EntityUid uid, SafetyDepositConsoleComponent component, BoundUIOpenedEvent args)
    {
        if (args.Actor is not { Valid: true } player)
            return;

        UpdateUI(uid, component, player);
    }

    private async void UpdateUI(EntityUid consoleUid, SafetyDepositConsoleComponent component, EntityUid player)
    {
        if (!TryComp<ActorComponent>(player, out var actor))
            return;

        var userId = actor.PlayerSession.UserId;
        if (!_bankSystem.TryGetCharacter(actor.PlayerSession, out _, out _, out var characterIndex))
            return;



        // Get all boxes owned by this character from database
        var ownedBoxes = await _dbManager.GetPlayerSafetyDepositBoxes(userId.UserId, characterIndex);

        var boxInfoList = new List<SafetyDepositBoxInfo>();
        foreach (var box in ownedBoxes)
        {
            // A box is considered deposited if:
            // - It has never been withdrawn (!LastWithdrawn.HasValue), OR
            // - It was withdrawn in the current round and still has items
            // A box is considered lost if it was withdrawn in a previous round and has no items
            bool isDeposited;
            if (!box.LastWithdrawn.HasValue)
                isDeposited = true;
            else if (box.LastWithdrawnRoundId.HasValue && box.LastWithdrawnRoundId.Value != _gameTicker.RoundId)
            {
                // Withdrawn in a previous round - lost regardless of items
                isDeposited = false;
            }
            else
            {
                // Withdrawn in current round - deposited only if it has items
                isDeposited = box.Items.Count > 0;
            }

            boxInfoList.Add(new (
                box.BoxId,
                box.OwnerName,
                isDeposited,
                box.Nickname,
                box.ProtoId,
                box.LastWithdrawn,
                box.LastWithdrawnRoundId
            ));
        }

        var boxInSlot = component.BoxSlot.Item;
        SafetyDepositBoxInfo? boxInSlotInfo = null;

        if (boxInSlot != null && TryComp<SafetyDepositBoxComponent>(boxInSlot, out var boxComp) && boxComp.BoxId.HasValue)
        {
            // Get label if it exists
            string? nickname = null;
            if (TryComp<LabelComponent>(boxInSlot.Value, out var labelComp))
            {
                nickname = labelComp.CurrentLabel;
            }

            if (!TryPrototype(boxInSlot.Value, out var boxProto))
                return;

            boxInSlotInfo = new SafetyDepositBoxInfo(
                boxComp.BoxId.Value,
                boxComp.OwnerName ?? "Unknown",
                false,
                nickname,
                boxProto.ToString(),
                null,
                null
            );
        }

        var state = new SafetyDepositConsoleState(
            boxInfoList,
            0, // No cash display needed anymore
            boxInSlot != null,
            boxInSlotInfo,
            GetBoxCost(component.SmallBoxProto),
            GetBoxCost(component.MediumBoxProto),
            GetBoxCost(component.LargeBoxProto),
            _gameTicker.RoundId
        );

        _uiSystem.SetUiState(consoleUid, SafetyDepositConsoleUiKey.Key, state);
    }

    private void OnPurchase(EntityUid uid, SafetyDepositConsoleComponent component, SafetyDepositPurchaseMessage args)
    {
        int cost;
        EntityPrototype prototypeId;
        if (args.Actor is not { Valid: true } player)
            return;

        if (!TryComp<ActorComponent>(player, out var actor))
            return;

        if (_prototypeManager.TryIndex(args.BoxProto, out var proto) && proto.TryComp<SafetyDepositBoxComponent>(out var boxComponent, _componentFactory))
        {
            cost = boxComponent.Cost;
            prototypeId = proto;
        }
        else
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · недопустимый размер");
            ConsolePopup(player, "Error: Invalid box size.");
            PlayDenySound(uid, component);
            return;
        }
        var userId = actor.PlayerSession.UserId;

        // Create the box in the database
        if (!_playerManager.TryGetSessionByEntity(player, out var session) || !_bankSystem.TryGetCharacter(session, out var prefs, out var profile, out var bankSlot))
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · нет данных персонажа");
            ConsolePopup(player, "Error: Could not load character data.");
            PlayDenySound(uid, component);
            return;
        }

        // Check bank account
        if (!TryComp<BankAccountComponent>(player, out var bank))
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · нет счёта");
            ConsolePopup(player, "Error: No bank account found.");
            PlayDenySound(uid, component);
            return;
        }

        long initialBankBalance = bank.Balance;
        var bankBalance = initialBankBalance;
        bankBalance -= cost;

        if (initialBankBalance < cost)
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · недостаточно средств");
            ConsolePopup(player, $"Insufficient funds. You need ${cost:N0}, but only have ${bank.Balance:N0} in your character account.");
            PlayDenySound(uid, component);
            return;
        }

        // Withdraw from bank
        var recovery = EntityManager.System<Content.Server._DeepLagoon.CrashRecovery.CrashRecoverySystem>();
        if (!recovery.CanProtectBuyer(player))
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · недоступна защита покупки");
            return;
        }
        var recoveryPayment = recovery.BeginPurchase(player, cost);
        if (!_bankSystem.TryBankWithdraw(session!, prefs!, profile, initialBankBalance - bankBalance, out var newBalance, recoveryPayment))
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · платёж отклонён");
            ConsolePopup(player, "Transaction failed.");
            PlayDenySound(uid, component);
            return;
        }

        _bankSystem.SetConfirmedBankBalance(player, newBalance.Value);
        _trace.Record(TraceKind.Payment, player, uid, detail: "Покупка банковской ячейки", count: cost);

        var characterIndex = bankSlot;
        var characterName = MetaData(player).EntityName;

        PurchaseBoxAsync(uid, component, player, userId.UserId, characterIndex, characterName, prototypeId, cost, recoveryPayment);
    }

    // got tired of doing this
    public int GetBoxCost(EntProtoId boxProto)
    {
        if (_prototypeManager.TryIndex(boxProto, out var proto) &&
            proto.TryComp<SafetyDepositBoxComponent>(out var boxComponent, _componentFactory))
            return boxComponent.Cost;
        else
            return 0;
    }

    private async void PurchaseBoxAsync(
        EntityUid consoleUid,
        SafetyDepositConsoleComponent component,
        EntityUid player,
        Guid userId,
        int characterIndex,
        string characterName,
        EntityPrototype prototypeId,
        int cost, Content.Server.Database.RecoveryPayment? recoveryPayment)
    {
        // Create box in database
        var box = await _dbManager.PurchaseSafetyDepositBox(userId, characterIndex, characterName, prototypeId.ID,
            identity: recoveryPayment?.Products[0]);

        // Spawn the physical box
        var boxEntity = Spawn(prototypeId.ID, Transform(player).Coordinates);
        var boxComp = EnsureComp<SafetyDepositBoxComponent>(boxEntity);

        boxComp.BoxId = box.BoxId;
        boxComp.OwnerId = userId;
        boxComp.CharacterIndex = characterIndex;
        boxComp.OwnerName = characterName;
        Dirty(boxEntity, boxComp);
        var recovery = EntityManager.System<Content.Server._DeepLagoon.CrashRecovery.CrashRecoverySystem>();
        recovery.AttachPurchase(boxEntity, recoveryPayment);
        recovery.BindPurchasedProduct(boxEntity, boxEntity);
        _trace.Record(TraceKind.Dispense, player, boxEntity, consoleUid, detail: "Банковская ячейка куплена", count: cost);

        // Try to put it in player's hands
        if (!_hands.TryPickupAnyHand(player, boxEntity))
        {
            _transform.SetLocalRotation(boxEntity, Angle.Zero);
        }

        // Mark the box as withdrawn so it shows "In World" in the UI
        await _dbManager.ClearSafetyDepositBoxItems(box.BoxId, _gameTicker.RoundId);

        ConsolePopup(player, $"Safety deposit box purchased! Box ID: {box.BoxId.ToString()[..8]}...");
        PlayConfirmSound(consoleUid, component);

        _adminLogger.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(player):actor} purchased safety deposit box {box.BoxId} for {cost} credits");

        UpdateUI(consoleUid, component, player);
    }

    private void OnDeposit(EntityUid uid, SafetyDepositConsoleComponent component, SafetyDepositDepositMessage args)
    {
        if (args.Actor is not { Valid: true } player)
            return;

        if (!TryComp<ActorComponent>(player, out var actor))
            return;

        // Check if there's a box in the slot
        var boxEntity = component.BoxSlot.Item;
        if (boxEntity == null)
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · пустой слот");
            ConsolePopup(player, "Please insert a safety deposit box.");
            PlayDenySound(uid, component);
            return;
        }

        if (!TryComp<SafetyDepositBoxComponent>(boxEntity.Value, out var boxComp) || !boxComp.BoxId.HasValue)
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · неверный предмет");
            ConsolePopup(player, "Invalid safety deposit box.");
            PlayDenySound(uid, component);
            return;
        }

        // Verify ownership
        var userId = actor.PlayerSession.UserId;
        if (!_bankSystem.TryGetCharacter(actor.PlayerSession, out _, out _, out var characterIndex))
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · нет данных персонажа");
            ConsolePopup(player, "Error: Could not load character data.");
            PlayDenySound(uid, component);
            return;
        }


        if (boxComp.OwnerId != userId.UserId || boxComp.CharacterIndex != characterIndex)
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · другой владелец");
            ConsolePopup(player, "This box does not belong to you.");
            PlayDenySound(uid, component);
            return;
        }

        // Serialize the contents
        if (!TryComp<StorageComponent>(boxEntity.Value, out var storageComp))
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · нет хранилища");
            ConsolePopup(player, "Error: Box has no storage.");
            PlayDenySound(uid, component);
            return;
        }

        _ = DepositBoxAsync(uid, component, player, boxEntity.Value, boxComp.BoxId.Value, storageComp);
    }

    internal async Task DepositBoxAsync(
        EntityUid consoleUid,
        SafetyDepositConsoleComponent component,
        EntityUid player,
        EntityUid boxEntity,
        Guid boxId,
        StorageComponent storageComp)
    {
        if (!_pendingBoxes.Add(boxId))
        {
            _trace.Record(TraceKind.Refusal, player, consoleUid, detail: "Банковская ячейка · операция уже выполняется");
            return;
        }

        int itemCount;
        try
        {
            if (!CanInsertContents(boxEntity, boxEntity) ||
                !TrySerializeContents(boxId, storageComp, out var contents))
            {
                _trace.Record(TraceKind.Refusal, player, consoleUid, detail: "Банковская ячейка · недопустимое содержимое");
                ConsolePopup(player, Loc.GetString("safety-deposit-invalid-contents"));
                PlayDenySound(consoleUid, component);
                return;
            }

            itemCount = contents.Count;
            var round = _gameTicker.RoundId;
            Dictionary<int, int> originals;
            var nickname = CompOrNull<LabelComponent>(boxEntity)?.CurrentLabel;
            var wasLocked = component.BoxSlot.Locked;
            _itemSlots.SetLock(consoleUid, component.BoxSlot, true);
            _savingBoxes.Add(boxEntity);
            try
            {
                _uiSystem.CloseUi(boxEntity, StorageComponent.StorageUiKey.Key);
                var keys = await _dbManager.DepositSafetyDepositBoxItems(boxId, contents, nickname: nickname);
                if (keys == null)
                {
                    ConsolePopup(player, Loc.GetString("safety-deposit-device-full"));
                    PlayDenySound(consoleUid, component);
                    return;
                }
                originals = keys;
            }
            finally
            {
                _savingBoxes.Remove(boxEntity);
                if (Exists(consoleUid))
                    _itemSlots.SetLock(consoleUid, component.BoxSlot, wasLocked);
            }

            if (_trace.Enabled && round == _gameTicker.RoundId)
            {
                var link = _trace.NewLink();
                _storedBoxes[boxId] = (boxEntity, link, originals);
                _trace.Record(TraceKind.Store, player, boxEntity, consoleUid, detail: "Банковская ячейка", count: itemCount, link: link);
                TraceContents(boxEntity, player, consoleUid, link, TraceKind.Store);
            }
            Del(boxEntity);
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to deposit safety deposit box {boxId}: {ex}");
            ShowOperationFailure(consoleUid, component, player);
            return;
        }
        finally
        {
            _pendingBoxes.Remove(boxId);
        }

        ConsolePopup(player, "Safety deposit box contents saved. The box has been stored.");
        PlayConfirmSound(consoleUid, component);
        _adminLogger.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(player):actor} deposited safety deposit box {boxId} with {itemCount} items");
        UpdateUI(consoleUid, component, player);
    }

    private bool TrySerializeContents(Guid boxId, StorageComponent storageComp,
        out List<(int Token, WayfarerSafetyDepositBoxItem Row)> contents)
    {
        contents = new(storageComp.Container.ContainedEntities.Count);
        foreach (var item in storageComp.Container.ContainedEntities)
        {
            string? snapshot;
            var stored = new WayfarerSafetyDepositBoxItem();
            var marked = new List<EntityUid>();
            try
            {
                if (!_devices.SnapshotDeposit(item, stored.Parts, marked))
                    return false;
                using var writer = new StringWriter();
                snapshot = _loader.TrySaveEntity(item, writer) ? writer.ToString() : null;
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to serialize item {ToPrettyString(item)} in safety deposit box {boxId}: {ex}");
                return false;
            }
            finally
            {
                foreach (var device in marked)
                    RemComp<DepositDeviceComponent>(device);
            }

            if (string.IsNullOrWhiteSpace(snapshot))
            {
                Log.Warning($"Cannot serialize item {ToPrettyString(item)} in safety deposit box {boxId}");
                return false;
            }

            stored.EntityData = snapshot;
            contents.Add(((int)item, stored));
        }

        return true;
    }

    private void OnWithdraw(EntityUid uid, SafetyDepositConsoleComponent component, SafetyDepositWithdrawMessage args)
    {
        if (args.Actor is not { Valid: true } player)
            return;

        if (!TryComp<ActorComponent>(player, out var actor))
            return;

        var userId = actor.PlayerSession.UserId;
        if (!_bankSystem.TryGetCharacter(actor.PlayerSession, out _, out _, out var characterIndex))
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · нет данных персонажа");
            return;
        }



        _ = WithdrawBoxAsync(uid, component, player, userId.UserId, characterIndex, args.BoxId);
    }

    private void OnReclaim(EntityUid uid, SafetyDepositConsoleComponent component, SafetyDepositReclaimMessage args)
    {
        if (args.Actor is not { Valid: true } player)
            return;

        if (!TryComp<ActorComponent>(player, out var actor))
            return;

        var userId = actor.PlayerSession.UserId;
        if (!_bankSystem.TryGetCharacter(actor.PlayerSession, out _, out _, out var characterIndex))
        {
            _trace.Record(TraceKind.Refusal, player, uid, detail: "Банковская ячейка · нет данных персонажа");
            return;
        }



        ReclaimBoxAsync(uid, component, player, userId.UserId, characterIndex, args.BoxId);
    }

    private async void ReclaimBoxAsync(
        EntityUid consoleUid,
        SafetyDepositConsoleComponent component,
        EntityUid player,
        Guid userId,
        int characterIndex,
        Guid boxId)
    {
        // Get box from database
        var box = await _dbManager.GetSafetyDepositBox(boxId);

        if (box == null)
        {
            _trace.Record(TraceKind.Refusal, player, consoleUid, detail: "Банковская ячейка · не найдена");
            ConsolePopup(player, "Box not found.");
            PlayDenySound(consoleUid, component);
            return;
        }

        // Verify ownership
        if (box.OwnerUserId != userId || box.CharacterIndex != characterIndex)
        {
            _trace.Record(TraceKind.Refusal, player, consoleUid, detail: "Банковская ячейка · другой владелец");
            ConsolePopup(player, "This box does not belong to you.");
            PlayDenySound(consoleUid, component);
            return;
        }

        // Verify box is actually lost (withdrawn in previous round with no items)
        bool isLost = box.LastWithdrawn.HasValue &&
                      box.LastWithdrawnRoundId.HasValue &&
                      box.LastWithdrawnRoundId.Value != _gameTicker.RoundId &&
                      box.Items.Count == 0;

        if (!isLost)
        {
            _trace.Record(TraceKind.Refusal, player, consoleUid, detail: "Банковская ячейка · уже существует");
            ConsolePopup(player, "This box is not lost and cannot be reclaimed.");
            PlayDenySound(consoleUid, component);
            return;
        }

        // Delete the database record
        await _dbManager.DeleteSafetyDepositBox(boxId);

        // Create a new database record for the replacement box
        var newBox = await _dbManager.PurchaseSafetyDepositBox(
            userId,
            characterIndex,
            MetaData(player).EntityName,
            box.ProtoId
        );

        // Spawn a new empty physical box
        string prototypeId = box.ProtoId;

        var boxEntity = Spawn(prototypeId, Transform(player).Coordinates);
        var boxComp = EnsureComp<SafetyDepositBoxComponent>(boxEntity);
        boxComp.BoxId = newBox.BoxId;
        boxComp.OwnerId = userId;
        boxComp.CharacterIndex = characterIndex;
        boxComp.OwnerName = MetaData(player).EntityName;
        Dirty(boxEntity, boxComp);

        // Mark the box as withdrawn in the current round (since we're giving them a physical box)
        await _dbManager.ClearSafetyDepositBoxItems(newBox.BoxId, _gameTicker.RoundId);

        // Restore nickname if one was saved
        if (!string.IsNullOrEmpty(box.Nickname))
        {
            _label.Label(boxEntity, box.Nickname);
        }

        // Try to put it in player's hands
        if (!_hands.TryPickupAnyHand(player, boxEntity))
        {
            _transform.SetLocalRotation(boxEntity, Angle.Zero);
        }

        _storedBoxes.Remove(boxId);
        _trace.Record(TraceKind.Dispense, player, boxEntity, consoleUid, detail: "Выдана замена утерянной банковской ячейки");
        ConsolePopup(player, "Lost box reclaimed! A new empty box has been issued.");
        PlayConfirmSound(consoleUid, component);

        _adminLogger.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(player):actor} reclaimed lost safety deposit box {boxId}");

        UpdateUI(consoleUid, component, player);
    }

    internal async Task WithdrawBoxAsync(
        EntityUid consoleUid,
        SafetyDepositConsoleComponent component,
        EntityUid player,
        Guid userId,
        int characterIndex,
        Guid boxId)
    {
        if (!_pendingBoxes.Add(boxId))
        {
            _trace.Record(TraceKind.Refusal, player, consoleUid, detail: "Банковская ячейка · операция уже выполняется");
            return;
        }

        EntityUid? stagedBox = null;
        try
        {
            var box = await _dbManager.GetSafetyDepositBox(boxId);
            if (box == null)
            {
                _trace.Record(TraceKind.Refusal, player, consoleUid, detail: "Банковская ячейка · не найдена");
                ConsolePopup(player, "Box not found.");
                PlayDenySound(consoleUid, component);
                return;
            }

            if (box.LastWithdrawn != null)
            {
                _trace.Record(TraceKind.Refusal, player, consoleUid, detail: "Банковская ячейка · уже выдана");
                ConsolePopup(player, "Box already withdrawn in world.");
                PlayDenySound(consoleUid, component);
                return;
            }

            if (box.OwnerUserId != userId || box.CharacterIndex != characterIndex)
            {
                _trace.Record(TraceKind.Refusal, player, consoleUid, detail: "Банковская ячейка · другой владелец");
                ConsolePopup(player, "This box does not belong to you.");
                PlayDenySound(consoleUid, component);
                return;
            }

            if (!TryComp<TransformComponent>(player, out var playerTransform) || playerTransform.MapID == MapId.Nullspace)
            {
                _trace.Record(TraceKind.Refusal, player, consoleUid, detail: "Банковская ячейка · получатель недоступен");
                return;
            }

            var fallback = _transform.GetMapCoordinates(player, playerTransform);
            // Stage the box outside the world until the database records the withdrawal.
            var boxEntity = Spawn(box.ProtoId, MapCoordinates.Nullspace);
            stagedBox = boxEntity;
            var boxComp = EnsureComp<SafetyDepositBoxComponent>(boxEntity);
            boxComp.BoxId = box.BoxId;
            boxComp.OwnerId = userId;
            boxComp.CharacterIndex = characterIndex;
            boxComp.OwnerName = MetaData(player).EntityName;
            Dirty(boxEntity, boxComp);

            if (!string.IsNullOrEmpty(box.Nickname))
                _label.Label(boxEntity, box.Nickname);

            if (!TryComp<StorageComponent>(boxEntity, out var storageComp))
            {
                Log.Error($"Safety deposit box {boxId} has no storage component");
                ShowOperationFailure(consoleUid, component, player);
                return;
            }

            var restored = _trace.Enabled && _storedBoxes.ContainsKey(boxId) ? new List<RestoredItem>() : null;
            foreach (var item in box.Items)
            {
                if (string.IsNullOrWhiteSpace(item.EntityData))
                {
                    Log.Warning($"Skipping empty legacy item {item.Id} in safety deposit box {boxId}");
                    continue;
                }

                if (!await TryRestoreItemAsync(boxId, (boxEntity, storageComp), item, restored))
                {
                    ShowOperationFailure(consoleUid, component, player, "safety-deposit-restore-failed");
                    return;
                }
            }

            if (TerminatingOrDeleted(boxEntity) ||
                !await _dbManager.ClearSafetyDepositBoxItems(boxId, _gameTicker.RoundId))
            {
                ShowOperationFailure(consoleUid, component, player);
                return;
            }

            stagedBox = null;
            var position = TryComp<TransformComponent>(player, out var currentTransform) && currentTransform.MapID != MapId.Nullspace
                ? currentTransform.Coordinates
                : _transform.ToCoordinates(fallback);
            _transform.SetCoordinates(boxEntity, position);
            var known = _storedBoxes.Remove(boxId, out var saved);
            if (_trace.Enabled)
            {
                var link = known ? saved.Link : _trace.NewLink();
                _trace.Observe(boxEntity);
                if (known)
                    _trace.Record(TraceKind.Alias, player, boxEntity, saved.Entity, consoleUid, "Банковская ячейка", link: link);
                _trace.Record(TraceKind.Restore, player, boxEntity, consoleUid, detail: "Банковская ячейка",
                    count: storageComp.Container.ContainedEntities.Count, link: link);
                TraceContents(boxEntity, player, consoleUid, link, TraceKind.Restore);
                if (known && restored != null)
                {
                    foreach (var (rowId, current, merged) in restored)
                    {
                        if (!saved.Originals.TryGetValue(rowId, out var previous) ||
                            !storageComp.Container.Contains(current))
                            continue;
                        if (merged > 0)
                            _trace.Record(TraceKind.Merge, player, current, boxEntity, new EntityUid(previous),
                                "Содержимое банковской ячейки", count: merged, link: link);
                        else
                            _trace.Record(TraceKind.Alias, player, current, new EntityUid(previous), consoleUid,
                                "Содержимое банковской ячейки", link: link);
                    }
                }
            }
            if (Exists(player))
                _hands.TryPickupAnyHand(player, boxEntity);

            ConsolePopup(player, "Safety deposit box retrieved.");
            PlayConfirmSound(consoleUid, component);
            _adminLogger.Add(LogType.Action, LogImpact.Medium,
                $"{ToPrettyString(player):actor} withdrew safety deposit box {boxId} with {storageComp.Container.ContainedEntities.Count} items");
            UpdateUI(consoleUid, component, player);
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to withdraw safety deposit box {boxId}: {ex}");
            ShowOperationFailure(consoleUid, component, player);
        }
        finally
        {
            _pendingBoxes.Remove(boxId);
            if (stagedBox is { } unissuedBox && !TerminatingOrDeleted(unissuedBox))
                Del(unissuedBox);
        }
    }

    private async Task<bool> TryRestoreItemAsync(Guid boxId, Entity<StorageComponent> box, WayfarerSafetyDepositBoxItem item,
        List<RestoredItem>? restored)
    {
        using var reader = new StringReader(item.EntityData);
        if (!_loader.TryLoadEntity(reader, $"safety deposit box {boxId}, item {item.Id}", out var loaded))
            return false;

        var entity = loaded.Value.Owner;
        var inserted = false;
        try
        {
            if (_devices.HasDepositData(entity))
            {
                await _mediaReads.WaitAsync();
                try
                {
                    var parts = await _dbManager.GetSafetyDepositParts(item.Id);
                    if (TerminatingOrDeleted(entity) || TerminatingOrDeleted(box.Owner) ||
                        !_devices.RestoreDeposit(entity, parts))
                    {
                        Log.Warning($"Cannot restore device contents for deposit box {boxId}, item {item.Id}");
                        return false;
                    }
                }
                finally
                {
                    _mediaReads.Release();
                }
            }

            EnsureComp<SafetyDepositStoredComponent>(entity);
            // Insert may distribute a stack across several earlier rows, leaving a separate
            // remainder or consuming the staged entity entirely. Preserve the gameplay behaviour.
            List<(EntityUid Id, StackComponent Stack, int Before)>? stacks = null;
            if (restored != null && HasComp<StackComponent>(entity))
            {
                foreach (var other in box.Comp.Container.ContainedEntities)
                    if (TryComp<StackComponent>(other, out var stack))
                        (stacks ??= new()).Add((other, stack, stack.Count));
            }
            inserted = _storage.Insert(box.Owner, entity, out _, storageComp: box.Comp, playSound: false);
            if (!inserted)
                Log.Warning($"Cannot restore item {item.Id} to safety deposit box {boxId}");
            else if (restored != null)
            {
                if (box.Comp.Container.Contains(entity))
                    restored.Add(new(item.Id, entity));
                if (stacks != null)
                {
                    foreach (var (id, stack, before) in stacks)
                        if (stack.Count > before)
                            restored.Add(new(item.Id, id, stack.Count - before));
                }
            }
            return inserted;
        }
        finally
        {
            if (!inserted && !TerminatingOrDeleted(entity))
                Del(entity);
        }
    }

    private void TraceContents(EntityUid parent, EntityUid player, EntityUid consoleUid, long link, TraceKind kind)
    {
        if (!TryComp<TransformComponent>(parent, out var transform))
            return;

        var children = transform.ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (HasComp<ItemComponent>(child))
            {
                if (kind == TraceKind.Restore)
                    _trace.Observe(child);
                _trace.Record(kind, player, child, parent, consoleUid, "Содержимое банковской ячейки", link: link);
            }
            TraceContents(child, player, consoleUid, link, kind);
        }
    }

    private void ShowOperationFailure(EntityUid consoleUid, SafetyDepositConsoleComponent component, EntityUid player,
        string message = "safety-deposit-operation-failed")
    {
        _trace.Record(TraceKind.Refusal, player, consoleUid, detail: "Банковская ячейка · ошибка сохранения или загрузки");
        if (Exists(player))
            ConsolePopup(player, Loc.GetString(message));
        if (Exists(consoleUid))
            PlayDenySound(consoleUid, component);
    }

    private void OnSlotChanged(EntityUid uid, SafetyDepositConsoleComponent component, ContainerModifiedMessage args)
    {
        // Update UI for anyone who has this console's UI open
        foreach (var actor in _uiSystem.GetActors(uid, SafetyDepositConsoleUiKey.Key))
        {
            UpdateUI(uid, component, actor);
        }
    }

    private void PlayDenySound(EntityUid uid, SafetyDepositConsoleComponent component)
    {
        _audio.PlayPvs(component.ErrorSound, uid);
    }

    private void PlayConfirmSound(EntityUid uid, SafetyDepositConsoleComponent component)
    {
        _audio.PlayPvs(component.ConfirmSound, uid);
    }

    private void ConsolePopup(EntityUid actor, string text)
    {
        _popup.PopupEntity(text, actor, actor);
    }
}
