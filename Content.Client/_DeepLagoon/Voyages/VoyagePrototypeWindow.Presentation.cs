using System.Linq;
using System.Numerics;
using Content.Client._DeepLagoon.Economy;
using Content.Client.Stylesheets;
using Content.Shared._DeepLagoon.Voyages;
using Content.Shared.Preferences;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client._DeepLagoon.Voyages;

public sealed partial class VoyagePrototypeWindow
{
    private readonly PanelContainer _sidebarPanel;
    private readonly Button _sidebarToggle;
    private readonly BoxContainer _sectionTabs;
    private readonly VoyageSystemPreview _systemPreview;
    private readonly List<Button> _sectionButtons = new();
    private readonly Dictionary<string, VoyageCustomerView> _previewCustomers = new();

    private void SetSidebarVisible(bool visible)
    {
        _sidebarPanel.Visible = visible;
        _sidebarToggle.Text = visible ? "›" : "‹";
        _sidebarToggle.ToolTip = visible ? "Скрыть панель заказов" : "Развернуть панель заказов";
    }

    private void InitializeSectionTabs()
    {
        var font = IoCManager.Resolve<IResourceCache>().NotoStack(size: 10);
        for (var index = 0; index < _details.ChildCount; index++)
        {
            var tab = index;
            var button = new Button
            {
                Name = "VoyageSection-" + index,
                HorizontalExpand = true,
                ToggleMode = true,
                MinWidth = 0
            };
            button.Label.FontOverride = font;
            button.Label.ClipText = true;
            button.RemoveStyleClass(ContainerButton.StyleClassButton);
            button.OnPressed += _ => { _details.CurrentTab = tab; RefreshSectionTabs(); };
            _sectionButtons.Add(button);
            _sectionTabs.AddChild(button);
        }
        RefreshSectionTabs();
    }

    private void RefreshSectionTabs()
    {
        for (var index = 0; index < _sectionButtons.Count; index++)
        {
            var button = _sectionButtons[index];
            var title = _details.GetActualTabTitle(index);
            button.Text = title;
            button.ToolTip = title;
            button.Pressed = _details.CurrentTab == index;
            var style = new StyleBoxFlat(Color.FromHex(button.Pressed ? "#404040" : "#202020"));
            style.SetContentMarginOverride(StyleBox.Margin.Horizontal, 4);
            style.SetContentMarginOverride(StyleBox.Margin.Vertical, 5);
            button.StyleBoxOverride = style;
        }
    }

    private static StyleBoxTexture RoundedPanel(string background)
    {
        var style = new StyleBoxTexture
        {
            Texture = IoCManager.Resolve<IResourceCache>().GetResource<TextureResource>("/Textures/Interface/Nano/rounded_button.svg.96dpi.png").Texture,
            Modulate = Color.FromHex(background)
        };
        style.SetPatchMargin(StyleBox.Margin.All, 6);
        // The card contents supply their own padding.
        style.SetContentMarginOverride(StyleBox.Margin.All, 0);
        return style;
    }

    private static RichTextLabel OrderText(string text)
    {
        var label = new RichTextLabel { HorizontalExpand = true };
        label.SetMessage(FormattedMessage.FromUnformatted(text));
        return label;
    }

    private VoyageCustomerView CustomerFor(VoyageOrder order)
    {
        var customer = order.Customer;
        if (customer == null && !_previewCustomers.TryGetValue(order.Id, out customer))
        {
            var appearance = VoyageCustomers.Appearance(order.Id, IoCManager.Resolve<IEntityManager>().System<VoyagePortraitCacheSystem>().Catalog);
            customer = new(HumanoidCharacterProfile.GetName(appearance.Species, appearance.Gender), appearance.Portrait);
            _previewCustomers.Add(order.Id, customer);
        }
        return customer;
    }

    private Control OrderCustomer(VoyageOrder order)
    {
        var customer = CustomerFor(order);
        var row = Row();
        row.AddChild(new VoyagePortraitControl
        {
            Name = "VoyageCustomerPortrait",
            Recipe = customer.Portrait,
            SetSize = new Vector2(64),
            Stretch = TextureRect.StretchMode.KeepAspectCentered,
            CanShrink = true,
            VerticalAlignment = VAlignment.Center
        });
        var text = Column(3);
        var title = Text(order.Title.Length > 0 ? order.Title : "Заказ на поставку", true);
        title.ToolTip = title.Text;
        text.AddChild(title);
        var name = OrderText(customer.Name);
        name.Name = "VoyageCustomerName";
        text.AddChild(name);
        var organization = OrderText(order.Buyer);
        organization.Name = "VoyageCustomerOrganization";
        organization.Modulate = Color.FromHex("#9CB1BD");
        text.AddChild(organization);
        row.AddChild(text);
        return Card(row, "#101820");
    }

    private void RenderOrderCards(VoyageDestination system)
    {
        // Snapshots may expire an order while its details are open.
        if (_order is { } selectedOrder)
            _order = system.Orders.FirstOrDefault(order => order.Id == selectedOrder.Id);

        if (system.Orders.Length == 0)
        {
            _orders.AddChild(Card(Text("Нет доступных заказов"), "#17232D"));
            return;
        }

        foreach (var order in system.Orders)
        {
            var body = Column(10);
            var category = Text(order.Category.Length > 0 ? "Торговля · " + order.Category : "Торговля");
            category.FontColorOverride = Color.FromHex("#9BEBD9");
            body.AddChild(category);
            body.AddChild(OrderCustomer(order));
            var description = order.Summary;
            if (description.Length == 0) description = order.Description;
            if (description.Length > 0) body.AddChild(OrderText(description));

            var goods = Row();
            var icon = new TradeItemPreview { SetSize = new Vector2(36), VerticalAlignment = VAlignment.Center };
            icon.SetPrototype(order.Prototype);
            goods.AddChild(icon);
            goods.AddChild(OrderText(Model.Live ? Model.Manifests.GetValueOrDefault(order.Id, order.Name) : order.Name + " ×" + order.Quantity));
            body.AddChild(goods);

            var total = Row();
            total.AddChild(Text("За весь заказ"));
            var reward = Text(Money(order.Reward), true);
            reward.Align = Label.AlignMode.Right;
            reward.FontColorOverride = Color.FromHex("#8EE4C0");
            total.AddChild(reward);
            body.AddChild(total);

            var contact = new Button { Text = "Открыть сеанс связи", HorizontalExpand = true,
                Disabled = _manualDispatchPending || _cartPending || _deliveryCart.ContainsKey(order.Id) };
            contact.OnPressed += _ => OpenContact(order);
            body.AddChild(contact);
            _orders.AddChild(Card(body, "#17232D"));
        }
    }

    private sealed class VoyageSystemPreview(VoyageMapControl map) : Control
    {
        public string SystemId = VoyagePrototype.Home;

        protected override void Draw(DrawingHandleScreen handle)
        {
            map.DrawSystemPortrait(handle, SystemId, PixelSizeBox);
        }
    }
}
