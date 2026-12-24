using Content.Shared._DeepLagoon.Reconstruction;
using Content.Server._DeepLagoon.Reserved;
using System.Diagnostics.CodeAnalysis;
using Content.Server._NF.Bank; // Frontier
using Content.Server.Cargo.Components;
using Content.Server.Labels.Components;
using Content.Shared._NF.Bank.Components; // Frontier
using Content.Server.Station.Components;
using Content.Shared.Cargo;
using Content.Shared.Cargo.BUI;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Events;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Database;
using Content.Shared.Emag.Systems;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Paper;
using Content.Shared.Station.Components;
using JetBrains.Annotations;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using System.Linq;
using Content.Shared._NF.Bank.BUI; // Frontier

namespace Content.Server.Cargo.Systems
{
    public sealed partial class CargoSystem
    {
        [Dependency] private SharedReconstructionSystem _trace = default!;
        [Dependency] private SharedTransformSystem _transformSystem = default!;
        [Dependency] private EmagSystem _emag = default!;

        /// <summary>
        /// How much time to wait (in seconds) before increasing bank accounts balance.
        /// </summary>
        private const int Delay = 10;

        private static readonly ProtoId<CargoProductPrototype> ReservedProduct = "DLReservedLustWish";
        // CargoOrderData retains the delivered entity ID, not the catalogue ID.
        private const string ReservedVendor = "VendingMachineLustWish";

        private bool IsReservedConsole(EntityUid uid)
            => MetaData(uid).EntityPrototype?.ID == "ComputerCargoOrders" &&
               Transform(uid).GridUid is { } grid && HasComp<DLReservedHotelGridComponent>(grid);

        // A console can be deleted before delivery. Bind the real order object, not its station-local number.
        private sealed record CargoTrace(EntityUid Console, EntityUid Actor, long Link);
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CargoOrderData, CargoTrace> _orderTraces = new();

        private void TraceOrder(TraceKind kind, CargoOrderData order, EntityUid console, EntityUid player, int cost = 0)
        {
            if (!_trace.Enabled)
                return;
            var link = _orderTraces.TryGetValue(order, out var previous) ? previous.Link : _trace.NewLink();
            if (kind is TraceKind.Order or TraceKind.Payment)
                _orderTraces.AddOrUpdate(order, new CargoTrace(console, player, link));
            var text = kind switch
            {
                TraceKind.Order => $"Груз №{order.OrderId} · {order.ProductId} · {order.Reason}",
                TraceKind.Payment => $"Оплачен груз №{order.OrderId} · {order.ProductId} · {cost} кр.",
                _ => $"Отменён груз №{order.OrderId} · {order.ProductId}",
            };
            _trace.Record(kind, player, console, detail: text, count: order.OrderQuantity, value: cost, link: link);
        }

        /// <summary>
        /// Keeps track of how much time has elapsed since last balance increase.
        /// </summary>
        private float _timer;

        private void InitializeConsole()
        {
            SubscribeLocalEvent<CargoOrderConsoleComponent, CargoConsoleAddOrderMessage>(OnAddOrderMessage);
            SubscribeLocalEvent<CargoOrderConsoleComponent, CargoConsoleRemoveOrderMessage>(OnRemoveOrderMessage);
            SubscribeLocalEvent<CargoOrderConsoleComponent, CargoConsoleApproveOrderMessage>(OnApproveOrderMessage);
            SubscribeLocalEvent<CargoOrderConsoleComponent, BoundUIOpenedEvent>(OnOrderUIOpened);
            SubscribeLocalEvent<CargoOrderConsoleComponent, ComponentInit>(OnInit);
            //SubscribeLocalEvent<CargoOrderConsoleComponent, InteractUsingEvent>(OnInteractUsing); //Frontier Disabled
            SubscribeLocalEvent<CargoOrderConsoleComponent, BankBalanceUpdatedEvent>(OnOrderBalanceUpdated);
            SubscribeLocalEvent<CargoOrderConsoleComponent, GotEmaggedEvent>(OnEmagged);
            SubscribeLocalEvent<CargoOrderConsoleComponent, GotUnEmaggedEvent>(OnUnemagged); // Frontier
            Reset();
        }

        // Frontier: disabled
        /*
        private void OnInteractUsing(EntityUid uid, CargoOrderConsoleComponent component, ref InteractUsingEvent args)
        {
            if (!HasComp<CashComponent>(args.Used))
                return;

            var price = _pricing.GetPrice(args.Used);

            if (price == 0)
                return;

            var stationUid = _station.GetOwningStation(args.Used);

            if (!TryComp(stationUid, out StationBankAccountComponent? bank))
                return;

            _audio.PlayPvs(component.ConfirmSound, uid);
            UpdateBankAccount(stationUid.Value, bank, checked((long) price));
            QueueDel(args.Used);
            args.Handled = true;
        }
        */
        // End Frontier

        private void OnInit(EntityUid uid, CargoOrderConsoleComponent orderConsole, ComponentInit args)
        {
            var station = _station.GetOwningStation(uid);
            UpdateOrderState(uid, orderConsole, station);
        }

        private void Reset()
        {
            _timer = 0;
        }

        private void OnEmagged(Entity<CargoOrderConsoleComponent> ent, ref GotEmaggedEvent args)
        {
            if (!_emag.CompareFlag(args.Type, EmagType.Interaction))
                return;

            if (_emag.CheckFlag(ent, EmagType.Interaction))
                return;

            args.Handled = true;
        }

        // Frontier: demag
        private void OnUnemagged(Entity<CargoOrderConsoleComponent> ent, ref GotUnEmaggedEvent args)
        {
            if (!_emag.CompareFlag(args.Type, EmagType.Interaction))
                return;

            if (!_emag.CheckFlag(ent, EmagType.Interaction))
                return;

            args.Handled = true;
        }
        // End Frontier: demag

        private void UpdateConsole(float frameTime)
        {
            _timer += frameTime;

            // TODO: Doesn't work with serialization and shouldn't just be updating every delay
            // client can just interp this just fine on its own.
            while (_timer > Delay)
            {
                _timer -= Delay;

                var stationQuery = EntityQueryEnumerator<StationBankAccountComponent>();
                while (stationQuery.MoveNext(out var uid, out var bank))
                {
                    var balanceToAdd = bank.IncreasePerSecond * Delay;
                    UpdateBankAccount(uid, bank, balanceToAdd);
                }

                var query = EntityQueryEnumerator<CargoOrderConsoleComponent>();
                while (query.MoveNext(out var uid, out var comp))
                {
                    if (!_uiSystem.IsUiOpen(uid, CargoConsoleUiKey.Orders)) continue;

                    var station = _station.GetOwningStation(uid);
                    UpdateOrderState(uid, comp, station);
                }
            }
        }

        #region Interface

        private void OnApproveOrderMessage(EntityUid uid, CargoOrderConsoleComponent component, CargoConsoleApproveOrderMessage args)
            => ApproveOrder(uid, component, args, refreshed: false);

        private void ApproveOrder(EntityUid uid, CargoOrderConsoleComponent component, CargoConsoleApproveOrderMessage args, bool refreshed)
        {
            if (args.Actor is not { Valid: true } player)
                return;

            var deferred = EntityManager.System<Content.Server._DeepLagoon.Economy.DeferredPurchaseSystem>();
            var pendingKey = "cargo:" + args.OrderId;
            if (deferred.IsPending(uid, player, pendingKey))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · заказ уже обрабатывается");
                return;
            }

            if (!_accessReaderSystem.IsAllowed(player, uid))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · нет доступа");
                ConsolePopup(args.Actor, Loc.GetString("cargo-console-order-not-allowed"));
                PlayDenySound(uid, component);
                return;
            }

            var station = _station.GetOwningStation(uid);

            // Frontier: orders require a bank account.
            if (!TryComp<BankAccountComponent>(player, out var bankAccount))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · нет счёта");
                ConsolePopup(args.Actor, Loc.GetString("cargo-console-nf-no-bank-account"));
                PlayDenySound(uid, component);
                return;
            }

            // No station to deduct from.
            // Frontier: no checks for StationData/StationBankAccount.
            if (station == null
                || !TryGetOrderDatabase(uid, out var dbUid, out var orderDatabase, component))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · не найдена станция или база заказов");
                ConsolePopup(args.Actor, Loc.GetString("cargo-console-station-not-found"));
                PlayDenySound(uid, component);
                return;
            }

            // Find our order again. It might have been dispatched or approved already
            var console = GetNetEntity(uid);
            var order = orderDatabase.Orders.Find(order =>
                args.OrderId == order.OrderId && order.Computer == console && !order.Approved);
            if (order == null)
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · заказ не найден или уже одобрен");
                return;
            }

            // Invalid order
            if (!_protoMan.HasIndex<EntityPrototype>(order.ProductId) ||
                order.ProductId == ReservedVendor && !IsReservedConsole(uid))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · недопустимый товар");
                ConsolePopup(args.Actor, Loc.GetString("cargo-console-invalid-product"));
                PlayDenySound(uid, component);
                return;
            }

            var available = Math.Max(0, orderDatabase.Capacity - GetOutstandingOrderCount(orderDatabase));
            if (order.OrderQuantity > available)
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · превышена вместимость");
                ConsolePopup(player, Loc.GetString("cargo-console-order-capacity",
                    ("requested", order.OrderQuantity), ("available", available)));
                PlayDenySound(uid, component);
                return;
            }

            order.BasePrice ??= order.Price;
            var currentPrice = CargoPrice(order.ProductId, order.BasePrice.Value);
            if (order.Price != currentPrice)
            {
                order.Price = currentPrice;
                UpdateOrderState(uid, component, station);
                if (!refreshed)
                {
                    var quantity = order.OrderQuantity;
                    var product = order.ProductId;
                    deferred.Enqueue(uid, player, pendingKey, CargoConsoleUiKey.Orders,
                        () => TryComp<CargoOrderConsoleComponent>(uid, out var current) && current == component &&
                            _station.GetOwningStation(uid) == station && orderDatabase.Orders.Contains(order) &&
                            !order.Approved && order.OrderQuantity == quantity && order.ProductId == product,
                        () => ApproveOrder(uid, component, args, refreshed: true));
                    _trace.Record(TraceKind.Action, player, uid, detail: "Карго · согласование изменённой цены", count: currentPrice);
                    ConsolePopup(player, Loc.GetString("dl-economy-price-changed"));
                    return;
                }
            }
            var total = (long) order.Price * order.OrderQuantity;
            if (order.OrderQuantity <= 0 || total < 0 || total > int.MaxValue)
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · неверное количество или цена");
                ConsolePopup(player, Loc.GetString("cargo-console-invalid-product"));
                PlayDenySound(uid, component);
                return;
            }

            var cost = (int) total;
            if (cost > bankAccount.Balance)
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · недостаточно средств");
                ConsolePopup(args.Actor, Loc.GetString("cargo-console-insufficient-funds", ("cost", cost)));
                PlayDenySound(uid, component);
                return;
            }

            var recovery = EntityManager.System<Content.Server._DeepLagoon.CrashRecovery.CrashRecoverySystem>();
            if (!recovery.CanProtectBuyer(player))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · недоступна защита покупки");
                return;
            }
            var recoveryPayment = recovery.BeginPurchase(player, cost, order.OrderQuantity);
            if (cost > 0 && !_bank.TryBankWithdraw(player, cost, recoveryPayment))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · платёж отклонён");
                ConsolePopup(player, Loc.GetString("cargo-console-payment-failed"));
                PlayDenySound(uid, component);
                return;
            }

            // Frontier: no cargo fulfillment check
            recovery.AttachPurchase(order, recoveryPayment);
            //var ev = new FulfillCargoOrderEvent((station.Value, stationData), order, (uid, component));
            //RaiseLocalEvent(ref ev); // Frontier
            //ev.FulfillmentEntity ??= station.Value; // Frontier

            // if (!ev.Handled)
            // {
            //     ev.FulfillmentEntity = TryFulfillOrder((station.Value, stationData), order, orderDatabase);

            //     if (ev.FulfillmentEntity == null)
            //     {
            //         ConsolePopup(args.Actor, Loc.GetString("cargo-console-unfulfilled"));
            //         PlayDenySound(uid, component);
            //         return;
            //     }
            // }
            // End Frontier

            EntityManager.System<Content.Server._DeepLagoon.Economy.SectorEconomySystem>().Purchased("cargo:" + order.ProductId, order.OrderQuantity);
            order.Approved = true;
            TraceOrder(TraceKind.Payment, order, uid, player, cost);
            _audio.PlayPvs(component.ConfirmSound, uid);

            if (!_emag.CheckFlag(uid, EmagType.Interaction))
            {
                var tryGetIdentityShortInfoEvent = new TryGetIdentityShortInfoEvent(uid, player);
                RaiseLocalEvent(tryGetIdentityShortInfoEvent);
                order.SetApproverData(tryGetIdentityShortInfoEvent.Title);

                // Frontier: silence cargo station
                // var message = Loc.GetString("cargo-console-unlock-approved-order-broadcast",
                //     ("productName", Loc.GetString(order.ProductName)),
                //     ("orderAmount", order.OrderQuantity),
                //     ("approver", order.Approver ?? string.Empty),
                //     ("cost", cost));
                // _radio.SendRadioMessage(uid, message, component.AnnouncementChannel, uid, escapeMarkup: false);
                // End Frontier: silence cargo station
            }

            ConsolePopup(player, Loc.GetString("cargo-console-order-queued", ("quantity", order.OrderQuantity)));

            // Log order approval
            _adminLogger.Add(LogType.Action, LogImpact.Low,
                $"{ToPrettyString(player):user} approved order [orderId:{order.OrderId}, quantity:{order.OrderQuantity}, product:{order.ProductId}, requester:{order.Requester}, reason:{order.Reason}] with balance at {bankAccount.Balance}");

            // orderDatabase.Orders.Remove(order); // Frontier

            // Frontier: account balances, taxing vendor purchases
            foreach (var (account, taxCoeff) in component.TaxAccounts)
            {
                if (!float.IsFinite(taxCoeff) || taxCoeff <= 0.0f)
                    continue;
                var tax = (int)Math.Floor(cost * taxCoeff);
                _bank.TrySectorDeposit(account, tax, LedgerEntryType.CargoTax);
            }
            // End Frontier

            UpdateOrders(station.Value);
        }

        // Frontier - consoleUid is required to find cargo pads
        // Only consoleUid is added thats the frontier change
        private EntityUid? TryFulfillOrder(EntityUid consoleUid, StationDataComponent stationData, CargoOrderData order, StationCargoOrderDatabaseComponent orderDatabase)
        {
            // No slots at the trade station
            _listEnts.Clear();
            GetTradeStations(stationData, ref _listEnts);
            EntityUid? tradeDestination = null;

            // Try to fulfill from any station where possible, if the pad is not occupied.
            foreach (var trade in _listEnts)
            {
                var tradePads = GetCargoPallets(consoleUid, trade, BuySellType.Buy);
                _random.Shuffle(tradePads);

                var freePads = GetFreeCargoPallets(trade, tradePads);
                if (freePads.Count >= order.OrderQuantity) //check if the station has enough free pallets
                {
                    foreach (var pad in freePads)
                    {
                        var coordinates = new EntityCoordinates(trade, pad.Transform.LocalPosition);

                        if (FulfillOrder(order, coordinates, orderDatabase.PrinterOutput))
                        {
                            tradeDestination = trade;
                            order.NumDispatched++;
                            if (order.OrderQuantity <= order.NumDispatched) //Spawn a crate on free pellets until the order is fulfilled.
                                break;
                        }
                    }
                }

                if (tradeDestination != null)
                    break;
            }

            return tradeDestination;
        }

        private void GetTradeStations(StationDataComponent data, ref List<EntityUid> ents)
        {
            foreach (var gridUid in data.Grids)
            {
                if (!_tradeQuery.HasComponent(gridUid))
                    continue;

                ents.Add(gridUid);
            }
        }

        private void OnRemoveOrderMessage(EntityUid uid, CargoOrderConsoleComponent component, CargoConsoleRemoveOrderMessage args)
        {
            if (args.Actor is not { Valid: true } player
                || !TryGetOrderDatabase(uid, out var dbUid, out var orderDatabase, component))
                return;

            var console = GetNetEntity(uid);
            var order = orderDatabase.Orders.Find(order => order.OrderId == args.OrderId && order.Computer == console);
            if (order == null)
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · заказ не найден");
                return;
            }

            if (!RemoveOrder(dbUid!.Value, order.OrderId, orderDatabase))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · заказ уже оплачен");
                ConsolePopup(player, Loc.GetString("cargo-console-order-already-paid"));
                PlayDenySound(uid, component);
            }
            else
                TraceOrder(TraceKind.Action, order, uid, player);
        }

        private void OnAddOrderMessage(EntityUid uid, CargoOrderConsoleComponent component, CargoConsoleAddOrderMessage args)
        {
            if (args.Actor is not { Valid: true } player)
                return;

            if (args.Amount <= 0)
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · неверное количество");
                return;
            }

            var bank = GetBankAccount(uid, component);

            if (!HasComp<BankAccountComponent>(player) && bank == null)
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · нет счёта");
                return;
            }

            if (!TryGetOrderDatabase(uid, out var dbUid, out var orderDatabase, component))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · база заказов недоступна");
                return;
            }

            if (args.Amount > orderDatabase.Capacity)
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · превышена вместимость");
                ConsolePopup(player, Loc.GetString("cargo-console-order-capacity",
                    ("requested", args.Amount), ("available", orderDatabase.Capacity)));
                PlayDenySound(uid, component);
                return;
            }

            if (!_protoMan.TryIndex<CargoProductPrototype>(args.CargoProductId, out var product))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · товар не найден");
                Log.Error($"Tried to add invalid cargo product {args.CargoProductId} as order!");
                return;
            }

            if (product.Group == CargoProductPrototype.ReservedGroup
                ? !IsReservedConsole(uid)
                : !component.AllowedGroups.Contains(product.Group))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · запрещённая группа товаров");
                return;
            }

            var data = GetOrderData(GetNetEntity(uid), args, product, GenerateOrderId(orderDatabase));

            if (!TryAddOrder(orderDatabase.Owner, data, orderDatabase))
            {
                _trace.Record(TraceKind.Refusal, player, uid, detail: "Карго · заказ отклонён");
                PlayDenySound(uid, component);
                return;
            }

            TraceOrder(TraceKind.Order, data, uid, player);
            // Log order addition
            _adminLogger.Add(LogType.Action, LogImpact.Low,
                $"{ToPrettyString(player):user} added order [orderId:{data.OrderId}, quantity:{data.OrderQuantity}, product:{data.ProductId}, requester:{data.Requester}, reason:{data.Reason}]");

        }

        private void OnOrderUIOpened(EntityUid uid, CargoOrderConsoleComponent component, BoundUIOpenedEvent args)
        {
            var station = _station.GetOwningStation(uid);
            UpdateOrderState(uid, component, station);
        }

        #endregion


        private void OnOrderBalanceUpdated(Entity<CargoOrderConsoleComponent> ent, ref BankBalanceUpdatedEvent args)
        {
            if (!_uiSystem.IsUiOpen(ent.Owner, CargoConsoleUiKey.Orders))
                return;

            UpdateOrderState(ent, ent.Comp, args.Station); // Frontier: add ent.Comp
        }

        // Frontier: custom UpdateOrderState function
        private void UpdateOrderState(EntityUid uid, CargoOrderConsoleComponent component, EntityUid? station)
        {
            if (!TryComp<StationCargoOrderDatabaseComponent>(station, out var orderDatabase))
                return;

            var uiUsers = _uiSystem.GetActors((uid, null), CargoConsoleUiKey.Orders);
            foreach (var user in uiUsers)
            {
                long balance = 0;

                if (TryComp<BankAccountComponent>(user, out var playerBank))
                {
                    balance = playerBank.Balance;
                }
                else if (TryComp<StationBankAccountComponent>(station, out var stationBank))
                {
                    balance = stationBank.Balance;
                }

                // Frontier - we only want to see orders made on the same computer, so filter them out
                var filteredOrders = orderDatabase.Orders
                    .Where(order => order.Computer == GetNetEntity(uid)).ToList();

                var state = new CargoConsoleInterfaceState(
                    MetaData(user).EntityName,
                    GetOutstandingOrderCount(orderDatabase),
                    orderDatabase.Capacity,
                    balance,
                    filteredOrders);

                if (EntityManager.System<Content.Server._DeepLagoon.Economy.SectorEconomySystem>().Enabled)
                    foreach (var product in _protoMan.EnumeratePrototypes<CargoProductPrototype>())
                        if (product.Group != CargoProductPrototype.ReservedGroup && component.AllowedGroups.Contains(product.Group))
                            state.Prices[product.ID] = CargoPrice(product.Product.Id, product.Cost);

                // This entry also publishes availability when dynamic prices are disabled.
                if (IsReservedConsole(uid))
                {
                    var vendor = _protoMan.Index(ReservedProduct);
                    state.Prices[vendor.ID] = vendor.Cost;
                }
                _uiSystem.SetUiState(uid, CargoConsoleUiKey.Orders, state);
            }
        }
        // End Frontier

        private void ConsolePopup(EntityUid actor, string text)
        {
            _popup.PopupCursor(text, actor);
        }

        private void PlayDenySound(EntityUid uid, CargoOrderConsoleComponent component)
        {
            _audio.PlayPvs(_audio.ResolveSound(component.ErrorSound), uid);
        }

        private int CargoPrice(string prototype, int basis)
            => prototype == ReservedVendor
                ? _protoMan.Index(ReservedProduct).Cost
                : (int)EntityManager.System<Content.Server._DeepLagoon.Economy.SectorEconomySystem>().Quote("cargo:" + prototype, basis, _protoMan.Index<EntityPrototype>(prototype));

        private CargoOrderData GetOrderData(NetEntity consoleUid, CargoConsoleAddOrderMessage args, CargoProductPrototype cargoProduct, int id)
        {
            return new CargoOrderData(id, cargoProduct.Product, cargoProduct.Name, CargoPrice(cargoProduct.Product.Id, cargoProduct.Cost), args.Amount, args.Requester, args.Reason, consoleUid) { BasePrice = cargoProduct.Cost };
        }

        public static int GetOutstandingOrderCount(StationCargoOrderDatabaseComponent component)
        {
            var amount = 0;

            foreach (var order in component.Orders)
            {
                if (!order.Approved)
                    continue;
                amount += order.OrderQuantity - order.NumDispatched;
            }

            return amount;
        }

        /// <summary>
        /// Updates all of the cargo-related consoles for a particular station.
        /// This should be called whenever orders change.
        /// </summary>
        private void UpdateOrders(EntityUid dbUid)
        {
            // Order added so all consoles need updating.
            var orderQuery = AllEntityQuery<CargoOrderConsoleComponent>();

            while (orderQuery.MoveNext(out var uid, out var comp))
            {
                var station = _station.GetOwningStation(uid);
                if (station != dbUid)
                    continue;

                UpdateOrderState(uid, comp, station);
            }

            var consoleQuery = AllEntityQuery<CargoShuttleConsoleComponent>();
            while (consoleQuery.MoveNext(out var uid, out var _))
            {
                var station = _station.GetOwningStation(uid);
                if (station != dbUid)
                    continue;

                UpdateShuttleState(uid, station);
            }
        }

        public bool AddAndApproveOrder(
            EntityUid dbUid,
            string spawnId,
            string name,
            int cost,
            int qty,
            string sender,
            string description,
            string dest,
            StationCargoOrderDatabaseComponent component,
            StationDataComponent stationData
        )
        {
            DebugTools.Assert(_protoMan.HasIndex<EntityPrototype>(spawnId));
            // Make an order
            var id = GenerateOrderId(component);
            var order = new CargoOrderData(id, spawnId, name, cost, qty, sender, description, null);

            // Approve it now
            order.SetApproverData(dest, sender);
            order.Approved = true;

            // Log order addition
            _adminLogger.Add(LogType.Action, LogImpact.Low,
                $"AddAndApproveOrder {description} added order [orderId:{order.OrderId}, quantity:{order.OrderQuantity}, product:{order.ProductId}, requester:{order.Requester}, reason:{order.Reason}]");

            // Add it to the list
            return TryAddOrder(dbUid, order, component);
        }

        private bool TryAddOrder(EntityUid dbUid, CargoOrderData data, StationCargoOrderDatabaseComponent component)
        {
            component.Orders.Add(data);
            UpdateOrders(dbUid);
            return true;
        }

        private static int GenerateOrderId(StationCargoOrderDatabaseComponent orderDB)
        {
            // We need an arbitrary unique ID to identify orders, since they may
            // want to be cancelled later.
            return ++orderDB.NumOrdersCreated;
        }

        public bool RemoveOrder(EntityUid dbUid, int index, StationCargoOrderDatabaseComponent orderDB)
        {
            var sequenceIdx = orderDB.Orders.FindIndex(order => order.OrderId == index && !order.Approved);
            if (sequenceIdx == -1)
                return false;

            orderDB.Orders.RemoveAt(sequenceIdx);
            UpdateOrders(dbUid);
            return true;
        }

        public void ClearOrders(StationCargoOrderDatabaseComponent component)
        {
            if (component.Orders.Count == 0)
                return;

            component.Orders.Clear();
        }

        /// <summary>
        /// Tries to fulfill the next outstanding order.
        /// </summary>
        internal bool FulfillNextOrder(List<NetEntity> consoleUidList, StationCargoOrderDatabaseComponent orderDB, EntityCoordinates spawn, string? paperProto)
        {
            for (var index = 0; index < orderDB.Orders.Count; index++)
            {
                var order = orderDB.Orders[index];
                if (!order.Approved || order.NumDispatched >= order.OrderQuantity
                    || order.Computer is not { } console || !consoleUidList.Contains(console))
                    continue;

                // A telepad on another grid must not redirect local stock through a relinked console.
                if (order.ProductId == ReservedVendor && !HasComp<DLReservedHotelGridComponent>(spawn.EntityId))
                    continue;

                if (!FulfillOrder(order, spawn, paperProto))
                    continue;

                order.NumDispatched++;
                if (order.NumDispatched >= order.OrderQuantity)
                    orderDB.Orders.Remove(order);

                return true;
            }

            return false;
        }

        /// <summary>
        /// Fulfills the specified cargo order and spawns paper attached to it.
        /// </summary>
        private bool FulfillOrder(CargoOrderData order, EntityCoordinates spawn, string? paperProto)
        {
            EntityUid item;
            try
            {
                item = Spawn(order.ProductId, spawn);
                EntityManager.System<Content.Server._DeepLagoon.CrashRecovery.CrashRecoverySystem>().BindPurchasedProduct(order, item);
            }
            catch (EntityCreationException e)
            {
                if (_trace.Enabled && _orderTraces.TryGetValue(order, out var failed))
                    _trace.Record(TraceKind.Refusal, failed.Actor, failed.Console, detail: "Карго · не удалось создать груз", link: failed.Link);
                Log.Error($"Could not deliver cargo order {order.OrderId} ({order.ProductId}): {e}");
                return false;
            }

            if (_trace.Enabled && _orderTraces.TryGetValue(order, out var source))
                _trace.Record(TraceKind.Dispense, source.Actor, item, source.Console,
                    detail: $"Груз №{order.OrderId} · {order.ProductId}", link: source.Link);
            // Ensure the item doesn't start anchored
            _transformSystem.Unanchor(item, Transform(item));

            try
            {
                PrintOrderReceipt(order, spawn, item, paperProto);
            }
            catch (Exception e)
            {
                // The goods have already been delivered. Retrying the order would duplicate them.
                Log.Error($"Could not print the receipt for delivered cargo order {order.OrderId}: {e}");
            }

            return true;
        }

        private void PrintOrderReceipt(CargoOrderData order, EntityCoordinates spawn, EntityUid item, string? paperProto)
        {
            if (paperProto == null)
                return;

            var printed = Spawn(paperProto, spawn);
            if (TryComp<PaperComponent>(printed, out var paper))
            {
                // fill in the order data
                var val = Loc.GetString("cargo-console-paper-print-name", ("orderNumber", order.OrderId));
                _metaSystem.SetEntityName(printed, val);

                _paperSystem.SetContent((printed, paper), Loc.GetString(
                        "cargo-console-paper-print-text",
                        ("orderNumber", order.OrderId),
                        ("itemName", MetaData(item).EntityName),
                        ("orderQuantity", order.OrderQuantity),
                        ("requester", order.Requester),
                        ("reason", order.Reason),
                        ("approver", order.Approver ?? string.Empty)));

                // attempt to attach the label to the item
                if (TryComp<PaperLabelComponent>(item, out var label))
                {
                    _slots.TryInsert(item, label.LabelSlot, printed, null);
                }
            }

        }

        #region Station

        private StationBankAccountComponent? GetBankAccount(EntityUid uid, CargoOrderConsoleComponent _)
        {
            var station = _station.GetOwningStation(uid);

            TryComp<StationBankAccountComponent>(station, out var bankComponent);
            return bankComponent;
        }

        private bool TryGetOrderDatabase(EntityUid uid, [MaybeNullWhen(false)] out EntityUid? dbUid, [MaybeNullWhen(false)] out StationCargoOrderDatabaseComponent dbComp, CargoOrderConsoleComponent _)
        {
            dbUid = _station.GetOwningStation(uid);
            return TryComp(dbUid, out dbComp);
        }

        #endregion
    }
}
