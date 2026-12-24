using System.Linq;
using System.Numerics;
using Content.Client._DeepLagoon.WebUI;
using Content.Client.UserInterface.Controls;
using Content.Shared._DeepLagoon.PersonalStorage;
using Robust.Client.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.Client._DeepLagoon.PersonalStorage;

public sealed class PersonalStorageWindow : FancyWindow
{
    public readonly TguiPanel Panel = new(inheritChatAppearance: false);
    public PersonalStorageWindow()
    {
        Title = Loc.GetString("dl-storage-title"); MinSize = new Vector2(460, 360); SetSize = new Vector2(840, 700);
        ContentsContainer.AddChild(Panel);
    }
}

public sealed class PersonalStorageTerminalBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private PersonalStorageWindow? _window;
    private string _search = "";
    private string _filter = "all";
    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<PersonalStorageWindow>();
        _window.Panel.OnClose += Close;
        _window.Panel.OnAction += Action;
        SendMessage(new PersonalStorageAction("refresh"));
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is not PersonalStorageUpdate state || _window == null) return;
        var labels = new TguiData();
        foreach (var key in new[] { "title", "description", "deposit-help", "capacity", "expand", "withdraw", "refresh", "empty", "previous", "next", "working",
                     "search", "list", "grid", "help", "contents", "contents-unknown", "contents-empty", "whole-container", "selected", "withdraw-selected", "clear", "select-all", "select-item", "choose-item", "delivery", "expand-confirm", "confirm", "cancel", "magnet", "magnet-help", "matches", "ready", "category", "category-all", "category-container", "category-gear", "category-material", "category-equipment" })
            labels.String(key, Loc.GetString("dl-storage-" + key));
        var data = new TguiData().Object("labels", labels).Bool("available", state.Available).Bool("busy", state.Busy)
            .Number("capacity", state.Capacity).Number("count", state.Count).Number("page", state.Page).Number("pages", state.Pages)
            .Number("matches", state.Matches).String("search", _search)
            .String("filter", _filter)
            .Bool("magnetAvailable", state.MagnetAvailable).Bool("magnetEnabled", state.MagnetEnabled)
            .String("expandToken", state.ExpandToken.ToString()).String("message", state.Message.Length == 0 ? "" : Loc.GetString(state.Message))
            .Array("items", state.Items.Select(item => new TguiData().String("id", item.Id.ToString())
                .String("name", item.Name).String("prototype", item.Prototype).Array("layers",
                    IoCManager.Resolve<IPrototypeManager>().HasIndex<EntityPrototype>(item.Prototype) ? TguiSpriteImages.Shared.Item(item.Prototype) : [])
                .Number("quantity", item.Quantity).Bool("busy", item.Busy).Bool("contentsKnown", item.Contents != null)
                .Array("contents", (item.Contents ?? []).Select(c => new TguiData().String("prototype", c.Prototype)
                    .String("name", c.Name).Number("quantity", c.Quantity)))));
        _window.Panel.SetState("PersonalStorage", data.ToString(), Loc.GetString("dl-storage-title"));
    }

    private void Action(string action, string payload)
    {
        if (!TguiActionData.TryParse(payload, out var data) || data == null) return;
        if (action == "refresh")
        {
            data.TryInt("page", out var page); _search = data.String("search") ?? _search;
            _filter = data.String("filter") ?? _filter;
            SendMessage(new PersonalStorageAction(action, page: page, search: _search, filter: _filter));
        }
        else if (action == "magnet") SendMessage(new PersonalStorageAction(action));
        else if (action == "withdrawSelected")
        {
            var ids = (data.String("ids") ?? "").Split(',').Take(50)
                .Select(id => Guid.TryParse(id, out var parsed) ? parsed : Guid.Empty).Where(id => id != Guid.Empty).ToArray();
            if (ids.Length > 0) SendMessage(new PersonalStorageAction(action, Guid.NewGuid(), items: ids));
        }
        else if (action == "expand" && Guid.TryParse(data.String("token"), out var token)) SendMessage(new PersonalStorageAction(action, token));
        else if (action == "withdraw" && Guid.TryParse(data.String("id"), out var item))
            SendMessage(new PersonalStorageAction(action, Guid.NewGuid(), item));
    }
}
