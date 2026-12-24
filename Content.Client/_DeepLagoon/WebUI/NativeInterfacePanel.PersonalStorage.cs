using System.Linq;
using Content.Client._DeepLagoon.Economy;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._DeepLagoon.WebUI;

public sealed partial class NativeInterfacePanel
{
    private bool _storageGrid, _storageHelp, _storageExpand;
    private string _storageActive = "";
    private readonly HashSet<string> _storageSelected = new();
    private void RebuildStorage() { _body.RemoveAllChildren(); PersonalStorage(); }

    private void PersonalStorage()
    {
        var labels = _data.Object("labels");
        Text(_body, labels.String("capacity") + ": " + _data.Int("count") + " / " + _data.Int("capacity"));
        if (_storageHelp)
        {
            Text(_body, labels.String("description")); Text(_body, labels.String("deposit-help"));
        }
        var enabled = _data.Bool("available") && !_data.Bool("busy");
        var token = _data.String("expandToken");
        var actions = Row(); _body.AddChild(actions);
        Button(actions, labels.String("expand"), () => { _storageExpand = !_storageExpand; RebuildStorage(); }, enabled);
        Button(actions, labels.String("help"), () => { _storageHelp = !_storageHelp; RebuildStorage(); });
        if (_storageExpand)
        {
            Text(_body, labels.String("expand-confirm"));
            Button(_body, labels.String("confirm"), () => { _storageExpand = false; Send("expand", new TguiData().String("token", token)); }, enabled);
            Button(_body, labels.String("cancel"), () => { _storageExpand = false; RebuildStorage(); });
        }
        var search = Field(_body, labels.String("search"), _data.String("search"));
        var category = _data.String("filter", "all");
        void Refresh(int page = 0) => Send("refresh", new TguiData().Number("page", page).String("search", search.Text).String("filter", category));
        Options(_body, new[] { "all", "container", "gear", "material", "equipment" }.Select(value => (value, labels.String("category-" + value))),
            value => { category = value; Refresh(); }, category);
        search.OnTextEntered += _ => Refresh();
        var toolbar = Row(); _body.AddChild(toolbar);
        Button(toolbar, labels.String("search"), () => Refresh());
        Button(toolbar, labels.String("list"), () => { _storageGrid = false; RebuildStorage(); });
        Button(toolbar, labels.String("grid"), () => { _storageGrid = true; RebuildStorage(); });
        Button(toolbar, labels.String("refresh"), () => Refresh(_data.Int("page")));
        if (_data.Bool("magnetAvailable"))
        {
            var magnet = new CheckBox { Text = labels.String("magnet"), Pressed = _data.Bool("magnetEnabled"), Disabled = !_data.Bool("available") };
            magnet.OnToggled += _ => Send("magnet"); _body.AddChild(magnet);
            Text(_body, labels.String("magnet-help"));
        }
        var items = _data.Array("items").ToList();
        _storageSelected.RemoveWhere(id => !items.Any(item => item.String("id") == id));
        var selectedLabel = new Label { Text = labels.String("selected") + ": " + _storageSelected.Count };
        _body.AddChild(selectedLabel);
        var withdraw = Button(_body, labels.String("withdraw-selected"), () =>
        {
            Send("withdrawSelected", new TguiData().String("ids", string.Join(',', _storageSelected))); _storageSelected.Clear();
        }, enabled && _storageSelected.Count > 0);
        Button(_body, labels.String("select-all"), () =>
        {
            foreach (var item in items.Where(i => !i.Bool("busy"))) _storageSelected.Add(item.String("id"));
            RebuildStorage();
        }, enabled);
        Button(_body, labels.String("clear"), () => { _storageSelected.Clear(); RebuildStorage(); });
        if (items.Count == 0) Text(_body, labels.String("empty"));
        var display = new GridContainer { Columns = _storageGrid ? 3 : 1, HorizontalExpand = true };
        _body.AddChild(display);
        foreach (var item in items)
        {
            var row = _storageGrid ? Column() : Row(); display.AddChild(row);
            var id = item.String("id");
            var check = new CheckBox { Text = labels.String("select-item"), Pressed = _storageSelected.Contains(id), Disabled = !enabled || item.Bool("busy") };
            check.OnToggled += ev =>
            {
                if (ev.Pressed) _storageSelected.Add(id); else _storageSelected.Remove(id);
                selectedLabel.Text = labels.String("selected") + ": " + _storageSelected.Count;
                withdraw.Disabled = !enabled || _storageSelected.Count == 0;
            };
            row.AddChild(check);
            var icon = new TradeItemPreview { SetSize = new(40, 40) }; icon.SetPrototype(item.String("prototype")); row.AddChild(icon);
            Button(row, item.String("name") + " × " + item.Int("quantity"), () => { _storageActive = id; RebuildStorage(); });
        }
        var active = items.FirstOrDefault(item => item.String("id") == _storageActive) ?? items.FirstOrDefault();
        if (active != null)
        {
            Text(_body, active.String("name")); Text(_body, labels.String("contents"));
            if (!active.Bool("contentsKnown")) Text(_body, labels.String("contents-unknown"));
            else foreach (var child in active.Array("contents")) Text(_body, child.String("name") + " × " + child.Int("quantity"));
            Button(_body, labels.String("withdraw"), () => Send("withdraw", new TguiData().String("id", active.String("id"))), enabled && !active.Bool("busy"));
        }
        var paging = Row(); _body.AddChild(paging);
        var page = _data.Int("page");
        Button(paging, labels.String("previous"), () => Refresh(page - 1), enabled && page > 0);
        Text(paging, (page + 1) + " / " + _data.Int("pages"));
        Button(paging, labels.String("next"), () => Refresh(page + 1), enabled && page + 1 < _data.Int("pages"));
        Text(_body, labels.String("delivery"));
        Text(_body, _data.Bool("busy") ? labels.String("working") : _data.String("message", labels.String("ready")));
    }
}
