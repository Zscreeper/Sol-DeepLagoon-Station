using Content.Client._DeepLagoon.Economy;
using Robust.Client.ResourceManagement;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client._DeepLagoon.WebUI;

public sealed partial class NativeInterfacePanel
{
    private static readonly string[] EconomyAccent = ["#A4BAC5", "#55D8C6", "#62AEFF", "#BC94FF", "#F6BB61"];
    private static readonly string[] EconomyHighlights =
    [
        "", "Цвет ника, обои и акценты Lagoon OS", "Личный фон и видеокамера",
        "Стили окон и значков, студийная камера, штатив и ноутбук", "5 наборов оформления и живые обои",
    ];

    private const string EconomyPortraitRoot = "/_DeepLagoon/Voyages/PortraitParts/Human/female/";
    private static readonly string[] EconomyPortraitLayers =
    [
        "default/base/head.png", "common/clothing/jacket.png", "default/hair/short.png",
        "default/brows/calm/default.png", "default/eyes/calm/default.png", "default/mouth/calm/default.png",
    ];

    private int _economyTab;
    private bool _economyPending;

    private sealed record EconomyTier(
        int Id, string Name, long Price, long? Quote, int Rate, int Discount, int Gift,
        int Loadout, int ActivePortraits, int LibraryPortraits)
    {
        public Color Accent => Color.FromHex(EconomyAccent[Id]);

        public static EconomyTier FromData(NativeUiData data)
        {
            var id = data.Int("id");
            var gameTier = Math.Max(0, id - 1);
            var activePortraits = gameTier + 1;
            return new EconomyTier(id, data.String("name"), Number("price", 0), Parse("quote"),
                data.Int("rate"), Metric("discount", gameTier * 5), Metric("gift", id switch { 2 => 100, 3 => 250, 4 => 1000, _ => 0 }),
                Metric("loadout", gameTier > 0 ? (gameTier + 1) * 3 : 0), Metric("activePortraits", activePortraits),
                Metric("libraryPortraits", id switch { 3 => 5, 4 => 10, _ => activePortraits }));

            long? Parse(string field) => long.TryParse(data.String(field), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                ? value : null;
            long Number(string field, long fallback) => Parse(field) ?? fallback;
            int Metric(string field, int fallback) => (int) Number(field, fallback);
        }
    }

    private void Economy()
    {
        _economyPending = false;
        if (_data.Int("invitationVisit") > 0) _economyTab = 2;
        if (_data.Bool("loading")) { Text(_body, "Загрузка Lagoon Coin…"); return; }
        if (!string.IsNullOrEmpty(_data.String("error")))
        {
            Text(_body, _data.String("error"));
            Button(_body, "Повторить загрузку", () => Send("retry"));
            return;
        }

        EconomyTitle(_body, "Баланс · " + _data.String("balance") + " LC", Color.FromHex(EconomyAccent[1]));
        Text(_body, _data.String("message"));
        var tabs = Row();
        _body.AddChild(tabs);
        var names = new[] { "Подписки", "Цвет OOC", "Приглашение друзей", "Коллекция", "Подарки и сроки" };
        var content = Column();
        for (var index = 0; index < names.Length; index++)
        {
            var tab = index;
            Button(tabs, names[tab], () => { _economyTab = tab; RenderTab(); });
        }
        _body.AddChild(content);
        RenderTab();

        void RenderTab()
        {
            content.RemoveAllChildren();
            switch (_economyTab)
            {
                case 1:
                    var color = Field(content, "Цвет никнейма OOC (#RRGGBB)", _data.String("color"));
                    Button(content, "Сохранить цвет", () => SubmitEconomy("color", color.Text), _data.Int("tier") > 0);
                    break;
                case 2:
                    var code = _data.String("referralCode");
                    Text(content, "Ваш реферальный код: " + code);
                    Button(content, "Копировать код", () => Send("copyReferral", new TguiData().String("code", code)), code.Length > 0);
                    if (_data.Bool("referrerBound"))
                        Text(content, "Код пригласившего уже закреплён за аккаунтом.");
                    else
                    {
                        var referral = Field(content, "Код пригласившего");
                        Button(content, "Закрепить код", () => SubmitEconomy("referral", referral.Text.Trim().ToUpperInvariant()));
                    }
                    break;
                case 3:
                    NativeCollection(content);
                    break;
                case 4:
                    NativeTerms(content);
                    break;
                default:
                    NativeSubscriptionStore(content);
                    break;
            }
        }
    }

    private string BoostySummary()
    {
        var b = _data.Object("benefits");
        return $"Boosty подряд · {b.Int("streak")} мес. · сейчас +{b.Int("currentBonus")}% · при продлении +{b.Int("nextBonus")}%";
    }

    private void NativeCollection(BoxContainer parent)
    {
        var b = _data.Object("benefits");
        var month = EconomyPanel(parent);
        EconomyTitle(month, "Коллекция месяца · " + b.String("season"), Color.FromHex(EconomyAccent[1]));
        Text(month, "Заберите комплект в Lagoon OS → Мастерская → Коллекции. Полученные предметы останутся у вас.");
        var items = new[] { "Обои рабочего стола", "Тема окон", "Корпус камеры", "Крышка ноутбука", "Стиль интерьера" };
        var levels = new[] { "Для всех", "Искра", "Импульс", "Сияние", "Сверхновая" };
        for (var i = 0; i < items.Length; i++)
            EconomyTitle(month, $"{(i <= _data.Int("tier") ? "✓ " : "")}{items[i]} · {levels[i]}", Color.FromHex(EconomyAccent[i]));
        var rewards = EconomyPanel(parent);
        var days = b.Int("days");
        EconomyTitle(rewards, $"Стаж поддержки · {days} дн.", Color.FromHex(EconomyAccent[3]));
        Text(rewards, BoostySummary());
        Text(rewards, b.Int("remaining") > 0
            ? $"До награды «{b.String("nextReward")}» · {b.Int("remaining")} дн."
            : "Все награды за стаж доступны.");
        foreach (var m in b.Array("milestones"))
            Text(rewards, $"{(days >= m.Int("month") * 30 ? "✓ " : "")}{m.Int("month")} мес. · {m.String("item")}");
        var usage = EconomyPanel(parent);
        EconomyTitle(usage, "За последние 30 дней", Color.FromHex(EconomyAccent[2]));
        Text(usage, $"За активную игру получено {b.String("earned")} LC. Бонус по ставке подписки ≈ {b.String("bonus")} LC. На декоре сэкономлено {b.String("saved")} LC.");
        Text(usage, "Данные собираются с обновления магазина. Месяц стажа равен 30 дням.");
    }

    private void NativeTerms(BoxContainer parent)
    {
        var box = EconomyPanel(parent);
        EconomyTitle(box, "Доступ за LC", Color.FromHex(EconomyAccent[1]));
        Text(box, "Для подарка нужен код друга из «Приглашения друзей». Привязка приглашения не изменится.");
        Text(box, "Продлить можно только действующий LC-уровень. Подарки Boosty за LC не начисляются.");
        var levels = _data.Array("subscriptions").ToArray();
        if (levels.Length == 0) return;
        var tier = Math.Max(1, _data.Int("passTier"));
        var gift = false;
        var form = Column();
        var choices = Column();
        var code = Field(form, "Код получателя · 20 символов");
        form.Visible = false;
        Options(box, new[] { ("self", "Себе"), ("gift", "Подарить другу") }, target =>
        {
            gift = target == "gift";
            form.Visible = gift;
            Draw();
        }, "self");
        Options(box, levels.Select(l => (l.String("id"), l.String("name"))), id =>
        {
            tier = int.Parse(id, CultureInfo.InvariantCulture);
            Draw();
        }, tier.ToString(CultureInfo.InvariantCulture));
        box.AddChild(form);
        box.AddChild(choices);
        code.OnTextChanged += _ => Draw();
        Draw();

        void Draw()
        {
            choices.RemoveAllChildren();
            var pass = _data.Int("passTier");
            if (!gift && pass > 0 && pass != tier)
            {
                Text(choices, "Выберите текущий LC-уровень или сначала повысьте его на вкладке «Подписки».");
                return;
            }
            var target = gift ? code.Text.Trim().ToUpperInvariant() : "self";
            var valid = !gift || target.Length == 20 && target != _data.String("referralCode") &&
                target.All(c => c is >= 'A' and <= 'F' or >= '0' and <= '9');
            if (!valid) Text(choices, "Введите код друга. Свой код использовать нельзя.");
            var level = levels.First(l => l.Int("id") == tier);
            long.TryParse(_data.String("balance"), out var balance);
            var prompt = Column();
            foreach (var term in _data.Object("benefits").Array("terms").Where(t => t.Int("tier") == tier))
            {
                var months = term.Int("months");
                if (!gift && months == 1) continue;
                var price = term.Int("price");
                var saved = level.Int("price") * months - price;
                var label = $"{months * 30} дней · {price:N0} LC" + (saved > 0 ? $" · экономия {saved:N0} LC" : "");
                Button(choices, label, () =>
                {
                    prompt.RemoveAllChildren();
                    Text(prompt, $"{level.String("name")} · {label}. Остаток {balance-price:N0} LC.");
                    if (gift) Text(prompt, "Код друга · " + target);
                    var product = $"{tier}:{months}:{price}:{target}";
                    Button(prompt, "Подтвердить покупку", () => SubmitEconomy("bundle", product));
                    Button(prompt, "Отмена", () => prompt.RemoveAllChildren());
                }, valid && price <= balance);
            }
            choices.AddChild(prompt);
        }
    }

    private void NativeSubscriptionStore(BoxContainer parent)
    {
        var free = new EconomyTier(0, "Без подписки", 0, 0, 2, 0, 0, 0, 1, 1);
        var products = _data.Array("subscriptions").Where(data => data.Int("id") is >= 1 and <= 4)
            .Select(EconomyTier.FromData).ToArray();
        var tiers = new[] { free }.Concat(products).ToArray();
        var active = tiers.FirstOrDefault(t => t.Id == _data.Int("tier")) ?? free;
        var purchased = products.FirstOrDefault(t => t.Id == _data.Int("passTier"));
        var passDays = double.TryParse(_data.String("passDays"), NumberStyles.Float, CultureInfo.InvariantCulture, out var days)
            && double.IsFinite(days) ? days : 0;
        long.TryParse(_data.String("balance"), out var balance);
        EconomyTitle(parent, "Действующий уровень · " + active.Name, active.Accent);
        if (purchased != null)
        {
            Text(parent, $"LC-доступ · {purchased.Name} · {passDays:0.#} дн.");
            if (_data.Bool("paused"))
                Text(parent, "Срок приостановлен, пока действует внешний доступ равного или более высокого уровня.");
        }

        BoxContainer? visibleConfirmation = null;
        foreach (var tier in products)
        {
            var upgrade = purchased != null && tier.Id > purchased.Id;
            var lower = purchased != null && tier.Id < purchased.Id;
            var cost = tier.Quote ?? (upgrade ? (long) Math.Ceiling((tier.Price - purchased!.Price) * passDays / 30) : tier.Price);
            var card = EconomyPanel(parent);
            EconomyTitle(card, tier.Name + (tier.Id == active.Id ? " · действует" : ""), tier.Accent);
            Text(card, $"{cost:N0} LC · {(upgrade ? "доплата до конца LC-периода" : "за 30 дней доступа")} · {tier.Rate} LC/ч");
            Text(card, EconomyHighlights[tier.Id]);
            var caption = lower ? "Активен старший LC-уровень"
                : tier.Id == purchased?.Id ? "Продлить" : upgrade ? "Повысить" : "Купить за LC";
            var confirmation = Column();
            confirmation.Visible = false;
            Button(card, caption, () =>
            {
                if (_economyPending) return;
                if (visibleConfirmation != null) visibleConfirmation.Visible = false;
                visibleConfirmation = confirmation;
                confirmation.RemoveAllChildren();
                confirmation.Visible = true;
                var purchase = upgrade ? "Повысить уровень до конца текущего LC-периода" : "Купить 30 дней доступа";
                Text(confirmation, $"{purchase} · {tier.Name} · {cost:N0} LC. Остаток {balance - cost:N0} LC.");
                Button(confirmation, "Подтвердить покупку", () =>
                {
                    if (_economyPending) return;
                    SubmitEconomy("pass", tier.Id.ToString(CultureInfo.InvariantCulture));
                    confirmation.RemoveAllChildren();
                    Text(confirmation, "Обработка…");
                });
                Button(confirmation, "Отмена", () => confirmation.Visible = false);
            }, !lower && balance >= cost);
            card.AddChild(confirmation);
            if (!lower && balance < cost)
                Text(card, $"Не хватает {cost - balance:N0} LC");
        }

        var comparison = EconomyPanel(parent);
        EconomyTitle(comparison, "Сравнение уровней", free.Accent);
        var scroll = new ScrollContainer { HScrollEnabled = true, VScrollEnabled = false, MinHeight = 400, HorizontalExpand = true };
        var grid = new GridContainer { Columns = tiers.Length + 1, HSeparationOverride = 10, VSeparationOverride = 3 };
        scroll.AddChild(grid);
        comparison.AddChild(scroll);
        EconomyTitle(grid, "Преимущество", free.Accent);
        foreach (var tier in tiers)
            EconomyTitle(grid, tier.Name, tier.Accent);
        ComparisonRow("Базовые LC в час", t => t.Rate.ToString());
        ComparisonRow("Скидка на декор", t => $"{t.Discount}%");
        ComparisonRow("Очки лодаута", t => $"+{t.Loadout}");
        ComparisonRow("Портреты активные / все", t => $"{t.ActivePortraits} / {t.LibraryPortraits}");
        ComparisonRow("Цвет ника в OOC", t => t.Id >= 1 ? "Есть" : "—");
        ComparisonRow("Стили реплик и свечение", t => t.Id >= 2 ? "Есть" : "—");
        ComparisonRow("Предметы лодаута и фото в КПК", t => t.Id >= 2 ? "Есть" : "—");
        ComparisonRow("GIF-портреты, до 5 МиБ", t => t.Id >= 3 ? "Есть" : "—");
        ComparisonRow("Импорт татуировок", t => t.Id >= 4 ? "Есть" : "—");
        ComparisonRow("Lagoon OS · обои и акценты", t => t.Id >= 1 ? "Есть" : "—");
        ComparisonRow("Личный фон · фото, картина, PNG/JPEG", t => t.Id >= 2 ? "Есть" : "—");
        ComparisonRow("Стили окон и значков", t => t.Id >= 3 ? "Есть" : "—");
        ComparisonRow("Наборы оформления", t => t.Id >= 4 ? "5" : t.Id >= 1 ? "1" : "—");
        ComparisonRow("Случайный фон и живые обои", t => t.Id >= 4 ? "Есть" : "—");
        ComparisonRow("Камера в лодауте · одна на выбор", t => t.Id >= 3 ? "Видео / студия" : t.Id == 2 ? "Видео" : "—");
        ComparisonRow("Штатив в лодауте", t => t.Id >= 3 ? "0 очков" : "—");
        ComparisonRow("Ноутбук Aurora в лодауте", t => t.Id >= 3 ? "0 очков" : "—");
        ComparisonRow("Lagoon Drive · Qb", t => new[] { "8", "16", "64", "256", "1 024" }[t.Id]);
        ComparisonRow("Виджеты рабочего стола", t => new[] { "2", "3", "5", "8", "12" }[t.Id]);
        ComparisonRow("Сохранённые темы браузера", t => new[] { "—", "2", "5", "10", "20" }[t.Id]);
        ComparisonRow("Облачные заметки", t => new[] { "5", "10", "30", "100", "250" }[t.Id]);
        ComparisonRow("Twinker · символов в посте", t => new[] { "500", "500", "1 000", "2 000", "4 000" }[t.Id]);
        ComparisonRow("Twinker · отложенные посты", t => new[] { "—", "—", "3", "15", "50" }[t.Id]);
        ComparisonRow("DeepTube · роликов в сутки", t => new[] { "3", "4", "8", "15", "25" }[t.Id]);
        ComparisonRow("DLChat · папки", t => new[] { "2", "4", "8", "15", "30" }[t.Id]);
        ComparisonRow("DLChat · наборы стикеров", t => new[] { "—", "—", "2", "5", "15" }[t.Id]);
        ComparisonRow("DLChat Business", t => new[] { "—", "—", "—", "Да", "Да" }[t.Id]);
        ComparisonRow("Совместное управление каналом", t => new[] { "—", "—", "—", "—", "Да" }[t.Id]);
        ComparisonRow("Сайты в Pages", t => new[] { "—", "—", "1", "3", "10" }[t.Id]);
        ComparisonRow("Сцены DeepTube", t => new[] { "1", "1", "2", "5", "10" }[t.Id]);
        ComparisonRow("Улучшения сообщества", t => new[] { "—", "1", "2", "4", "10" }[t.Id]);
        ComparisonRow("Плейлисты DeepTube", t => new[] { "3", "5", "15", "30", "100" }[t.Id]);
        foreach (var feature in _data.Object("benefits").Array("rows"))
            ComparisonRow(feature.String("title"), t => feature.String(t.Id switch
            {
                1 => "spark", 2 => "impulse", 3 => "shine", 4 => "nova", _ => "free"
            }));
        EconomyPreview(parent, tiers, active);

        var boosty = EconomyPanel(parent);
        EconomyTitle(boosty, "Поддержка на Boosty", Color.FromHex(EconomyAccent[4]));
        Text(boosty, BoostySummary());
        Text(boosty, "2-й месяц +10%, 3-й +20%, с 4-го +40%. После перерыва серия начинается заново. При повышении бонус действует на разницу подарков.");
        var nextBonus = _data.Object("benefits").Int("nextBonus");
        Text(boosty, "Подарок LC начисляется за подтверждённый оплаченный период Boosty. При покупке доступа за LC подарка нет.");
        foreach (var tier in products)
            EconomyTitle(boosty, $"{tier.Name} · {tier.Gift:N0} LC · при продлении {tier.Gift * (100 + nextBonus) / 100:N0} LC", tier.Accent);
        Button(boosty, "Открыть Boosty", () => Send("boosty"));

        void ComparisonRow(string label, Func<EconomyTier, string> value)
        {
            EconomyTitle(grid, label, free.Accent);
            foreach (var tier in tiers)
                EconomyTitle(grid, value(tier), tier.Id == active.Id ? tier.Accent : Color.White);
        }
    }

    private void EconomyPreview(BoxContainer parent, EconomyTier[] tiers, EconomyTier active)
    {
        var panel = EconomyPanel(parent);
        EconomyTitle(panel, "Примерка преимуществ", active.Accent);
        var tier = active.Id > 0 ? active : tiers.FirstOrDefault(t => t.Id == 2) ?? active;
        var testColor = Color.FromHex(EconomyAccent[1]);
        var bubble = "Обычная";
        var bubbles = new[] { ("Обычная", "#263743"), ("Синяя", "#172d46"), ("Зелёная", "#153929"),
            ("Янтарная", "#3b2817"), ("Фиолетовая", "#322344") };
        var example = Column();
        var calculator = Column();
        Text(calculator, "Доход без бонусов за фракцию и задания.");
        var hours = Field(calculator, "Часов активной игры", "10");
        var decor = Field(calculator, "Цена декора без скидки, LC", "1000");
        var estimate = new Label();
        var discount = new Label();
        calculator.AddChild(estimate);
        calculator.AddChild(discount);

        Options(panel, tiers.Select(t => (t.Name, t.Name)), value =>
        {
            tier = tiers.First(t => t.Name == value);
            panel.UserInterfaceManager.DeferAction(RenderExample);
        }, tier.Name);
        panel.AddChild(example);
        panel.AddChild(calculator);
        hours.OnTextChanged += _ => Estimate();
        decor.OnTextChanged += _ => Estimate();
        RenderExample();

        void Estimate()
        {
            var played = ReadExampleValue(hours.Text, 10000);
            var decorPrice = ReadExampleValue(decor.Text, 1000000000);
            var price = (decorPrice * (100 - tier.Discount) + 99) / 100;
            estimate.Text = $"{played * tier.Rate:N0} LC · без подписки {played * 2:N0} LC";
            discount.Text = $"Декор · к оплате {price:N0} LC · экономия {decorPrice - price:N0} LC";
        }

        void RenderExample()
        {
            example.RemoveAllChildren();
            var chat = new Label { Text = "OOC · " + _data.String("playerName", "Ваш ник") + " говорит: Всем привет!" };
            chat.FontColorOverride = tier.Id >= 1 ? testColor : Color.FromHex(EconomyAccent[0]);
            example.AddChild(chat);
            if (tier.Id >= 1)
            {
                var colors = Row();
                example.AddChild(colors);
                var colorNames = new[] { "Бирюзовый", "Синий", "Фиолетовый", "Янтарный" };
                for (var i = 0; i < colorNames.Length; i++)
                {
                    var color = Color.FromHex(EconomyAccent[i + 1]);
                    Button(colors, colorNames[i], () => chat.FontColorOverride = testColor = color);
                }
            }

            var speech = new PanelContainer { HorizontalExpand = true };
            speech.AddChild(new Label { Text = "Встречаемся в холле." });
            example.AddChild(speech);
            if (tier.Id >= 2)
                Options(example, bubbles.Select(item => (item.Item1, item.Item1)), value =>
                {
                    bubble = value;
                    DrawBubble();
                }, bubble);
            DrawBubble();

            EconomyTitle(example, "Профиль Twinker", tier.Accent);
            var banner = new PanelContainer { HorizontalExpand = true };
            var identity = Row();
            var avatar = new PanelContainer();
            avatar.AddChild(EconomyExamplePortrait());
            identity.AddChild(avatar);
            var handle = new Label { Text = "Мира · @mira" };
            identity.AddChild(handle);
            banner.AddChild(identity);
            example.AddChild(banner);
            void ShowProfile(bool custom)
            {
                banner.PanelOverride = new StyleBoxFlat(Color.FromHex(custom && tier.Id >= 2 ? "#292039" : "#183541"));
                var frame = custom && tier.Id >= 2 ? tier.Id >= 3 ? "#F4A8CC" : "#6BE4BF" : "#113440";
                avatar.PanelOverride = new StyleBoxFlat(Color.FromHex(frame)) { ContentMarginLeftOverride = 3,
                    ContentMarginRightOverride = 3, ContentMarginTopOverride = 3, ContentMarginBottomOverride = 3 };
                handle.FontColorOverride = Color.FromHex(custom && tier.Id > 0 ? "#6BE4BF" : "#FFFFFF");
            }
            ShowProfile(true);
            var profileButtons = Row();
            Button(profileButtons, "Без оформления", () => ShowProfile(false));
            Button(profileButtons, "Оформление уровня", () => ShowProfile(true), tier.Id > 0);
            example.AddChild(profileButtons);
            var portraitRow = Row();
            portraitRow.AddChild(EconomyExamplePortrait());
            var portraitText = Column();
            Text(portraitText, $"Портреты · {tier.ActivePortraits} активно · {tier.LibraryPortraits} в библиотеке");
            var slots = Row();
            portraitText.AddChild(slots);
            for (var index = 0; index < tier.LibraryPortraits; index++)
                EconomyTitle(slots, index < tier.ActivePortraits ? "■" : "□", tier.Accent);
            portraitRow.AddChild(portraitText);
            example.AddChild(portraitRow);

            var loadout = Row();
            var speaker = new TradeItemPreview { MinWidth = 64, MinHeight = 48 };
            speaker.SetPrototype("DLPortableJukebox");
            loadout.AddChild(speaker);
            var loadoutText = Column();
            Text(loadoutText, $"Очки лодаута · +{tier.Loadout}");
            Text(loadoutText, "Неоновая ручная колонка · с уровня «Импульс»");
            loadout.AddChild(loadoutText);
            example.AddChild(loadout);
            EconomyDesktopPreview(example, tier);
            Estimate();

            void DrawBubble()
            {
                var background = tier.Id >= 2 ? bubbles.First(item => item.Item1 == bubble).Item2 : bubbles[0].Item2;
                speech.PanelOverride = new StyleBoxFlat(Color.FromHex(background));
            }
        }
    }

    private static void EconomyDesktopPreview(Control parent, EconomyTier tier)
    {
        var wallpapers = new[] { "Прилив", "Закат", "Полярная ночь", "Риф" };
        var colors = new[] { "#0B5361", "#A45747", "#34366D", "#277265" };
        var accents = new[] { "#55D8C6", "#62AEFF", "#BC94FF", "#F6BB61", "#F08FA9" };
        var windowStyles = new[] { "Обычные", "Строгие", "Скруглённые" };
        var icons = new[] { "Фирменные", "Контур", "Одноцветные" };
        var wallpaper = 0;
        var accent = 0;
        var frame = 0;
        var icon = 0;
        EconomyTitle(parent, "Рабочий стол Lagoon OS", tier.Accent);
        var controls = new GridContainer { Columns = 2, HSeparationOverride = 8, VSeparationOverride = 4 };
        parent.AddChild(controls);
        var desktop = new EconomyDesktopWallpaper { HorizontalExpand = true };
        var contents = Column();
        var appIcons = new Label();
        var window = new PanelContainer();
        var exampleTitle = new Label();
        var taskbar = new Label { Text = "Lagoon OS                              14:32" };
        contents.AddChild(appIcons);
        contents.AddChild(window);
        window.AddChild(exampleTitle);
        contents.AddChild(taskbar);
        desktop.AddChild(contents);
        parent.AddChild(desktop);
        var wallpapersChoice = Choice("Обои", wallpapers, tier.Id >= 1, index => wallpaper = index);
        Choice("Акцент", accents, tier.Id >= 1, index => accent = index);
        Choice("Окна", windowStyles, tier.Id >= 3, index => frame = index);
        Choice("Значки", icons, tier.Id >= 3, index => icon = index);
        if (tier.Id >= 4)
        {
            var live = new CheckBox { Text = "Живые обои" };
            live.OnToggled += args => desktop.SetLive(args.Pressed);
            parent.AddChild(live);
            Button(parent, "Показать случайный фон", () =>
            {
                wallpaper = (wallpaper + Random.Shared.Next(1, wallpapers.Length)) % wallpapers.Length;
                wallpapersChoice.SelectId(wallpaper);
                Draw();
            });
        }
        Text(parent, tier.Id < 1 ? "Обои и акценты · с «Искры»." : tier.Id >= 4
            ? "5 наборов · случайный фон при входе · живые обои можно отключить."
            : "1 набор оформления.");
        if (tier.Id >= 2)
            Text(parent, "Личный фон · фото, картина, PNG или JPEG по правилам КПК.");
        if (tier.Id >= 3)
            Text(parent, "Лодаут · одна камера за 0 очков. Видеокамера снимает фото и видео, студийная также ведёт эфиры. Штатив и ноутбук Aurora можно взять вместе с камерой за 0 очков.");
        else if (tier.Id == 2)
            Text(parent, "Лодаут · видеокамера для фото и видео за 0 очков.");
        Draw();

        OptionButton Choice(string title, string[] options, bool enabled, Action<int> select)
        {
            var group = Column();
            controls.AddChild(group);
            Text(group, title);
            var picker = Options(group, options.Select(value => (value, value)), value =>
            {
                select(Array.IndexOf(options, value));
                Draw();
            }, options[0]);
            picker.Disabled = !enabled;
            return picker;
        }

        void Draw()
        {
            var selected = Color.FromHex(accents[accent]);
            desktop.SetBackground(Color.FromHex(colors[wallpaper]));
            window.PanelOverride = new EconomyDesktopWindowStyleBox(
                Color.FromHex(frame switch { 1 => "#091726", 2 => "#2A3A54", _ => "#152C40" }),
                frame switch { 1 => 0, 2 => 10, _ => 4 });
            exampleTitle.Text = "▣ Галерея";
            taskbar.FontColorOverride = exampleTitle.FontColorOverride = selected;
            appIcons.Text = icon switch
            {
                1 => "◇ Галерея      ▱ Заметки      ○ Браузер",
                2 => "■ Галерея      ■ Заметки      ■ Браузер",
                _ => "◈ Галерея      ▤ Заметки      ◉ Браузер"
            };
            appIcons.FontColorOverride = icon == 2 ? selected : Color.White;
        }
    }

    private sealed class EconomyDesktopWallpaper : PanelContainer
    {
        private readonly StyleBoxFlat _paint = new();
        private Color _background;
        private bool _live;
        private float _phase;

        public EconomyDesktopWallpaper() => PanelOverride = _paint;

        public void SetBackground(Color background)
        {
            _background = background;
            _paint.BackgroundColor = background;
        }

        public void SetLive(bool live)
        {
            _live = live;
            _phase = 0;
            _paint.BackgroundColor = _background;
        }

        protected override void FrameUpdate(FrameEventArgs args)
        {
            base.FrameUpdate(args);
            if (!_live)
                return;
            _phase = (_phase + args.DeltaSeconds) % 8;
            var gain = 1f + 0.15f * (1f - MathF.Cos(_phase * MathF.PI / 4));
            _paint.BackgroundColor = new Color(_background.R * gain, _background.G * gain, _background.B * gain);
        }
    }

    private sealed class EconomyDesktopWindowStyleBox(Color color, float radius) : StyleBox
    {
        protected override float GetDefaultContentMargin(Margin margin) => 6;

        protected override void DoDraw(DrawingHandleScreen handle, UIBox2 box, float uiScale)
        {
            var r = MathF.Min(radius * uiScale, MathF.Min(box.Width, box.Height) * 0.5f);
            if (r <= 0)
            {
                handle.DrawRect(box, color);
                return;
            }

            handle.DrawRect(new UIBox2(box.Left + r, box.Top, box.Right - r, box.Bottom), color);
            handle.DrawRect(new UIBox2(box.Left, box.Top + r, box.Right, box.Bottom - r), color);
            handle.DrawCircle(new Vector2(box.Left + r, box.Top + r), r, color);
            handle.DrawCircle(new Vector2(box.Right - r, box.Top + r), r, color);
            handle.DrawCircle(new Vector2(box.Left + r, box.Bottom - r), r, color);
            handle.DrawCircle(new Vector2(box.Right - r, box.Bottom - r), r, color);
        }
    }

    private static LayoutContainer EconomyExamplePortrait()
    {
        var preview = new LayoutContainer { MinWidth = 64, MinHeight = 64 };
        var cache = IoCManager.Resolve<IResourceCache>();
        foreach (var layer in EconomyPortraitLayers)
        {
            if (!cache.TryGetResource<TextureResource>(EconomyPortraitRoot + layer, out var resource))
                continue;

            var image = new TextureRect
            {
                CanShrink = true,
                Stretch = TextureRect.StretchMode.KeepAspectCentered,
                Texture = resource.Texture,
            };
            preview.AddChild(image);
            LayoutContainer.SetAnchorPreset(image, LayoutContainer.LayoutPreset.Wide);
        }
        return preview;
    }

    private void SubmitEconomy(string action, string product)
    {
        if (_economyPending) return;
        _economyPending = true;
        Send(action, new TguiData().String("product", product).String("order", Guid.NewGuid().ToString()));
    }

    private static long ReadExampleValue(string input, long max) =>
        long.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? Math.Clamp(value, 0, max) : 0;

    private static BoxContainer EconomyPanel(Control parent)
    {
        var panel = new PanelContainer
        {
            HorizontalExpand = true,
            PanelOverride = new StyleBoxFlat(Color.FromHex("#142630")),
        };
        var content = Column();
        content.Margin = new Thickness(10);
        panel.AddChild(content);
        parent.AddChild(panel);
        return content;
    }

    private static void EconomyTitle(Control parent, string text, Color accent) =>
        parent.AddChild(new Label { Text = text, FontColorOverride = accent });
}
