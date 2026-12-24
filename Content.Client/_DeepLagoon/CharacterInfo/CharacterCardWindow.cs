using System.Numerics;
using System.Linq;
using Content.Client._DeepLagoon.InteractionPanel;
using Content.Client._DeepLagoon.WebUI;
using Content.Client.UserInterface.Controls;
using Content.Shared.DetailExaminable;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Enums;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client._DeepLagoon.CharacterInfo;
public sealed class CharacterCardWindow : FancyWindow
{
    private readonly EntityUid _entity;
    private readonly int _slot;
    private readonly TguiPanel _panel = new();
    // Clothing masks must render offscreen, without changing the world's render state.
    private readonly InteractionPanelSpriteView _sprite = new() { Stretch = SpriteView.StretchMode.Fill, OverrideDirection = Direction.South, MouseFilter = MouseFilterMode.Ignore };
    private static readonly Direction[] Directions = { Direction.South, Direction.West, Direction.North, Direction.East };
    private int _direction;
    private readonly CardHost _host;
    private readonly TguiData _data;
    private readonly Dictionary<string, string> _headshots = new();
    private (byte Erp, byte NonCon, byte Vore) _consents;
    private CharacterCardWindow(EntityUid entity, string name, string speciesName, string flavor, string ooc, byte erp, byte nonCon, byte vore, int slot)
    {
        _entity = entity;
        _slot = slot;
        _consents = (erp, nonCon, vore);
        Title=Loc.GetString("dl-character-card-title"); SetSize=new Vector2(950,740); MinSize=new Vector2(640,600);
        _sprite.SetEntity(entity);
        _data=new TguiData().String("name",name).String("speciesName",speciesName).String("flavor",flavor).String("ooc",ooc).Number("erp",erp).Number("noncon",nonCon).Number("vore",vore);
        _host=new CardHost(_panel,_sprite); ContentsContainer.AddChild(_host);
        _panel.OnAction += (action,_)=>
        {
            if(action=="close")Close();
            else if (action is "char_left" or "char_right")
            {
                _direction = (_direction + (action == "char_left" ? 3 : 1)) % Directions.Length;
                _sprite.OverrideDirection = Directions[_direction];
                _sprite.InvalidateMeasure();
            }
        };
        _panel.SetState("CharacterCard",_data.ToString());
        OnClose+=Dispose;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        // Lobby previews use the edited profile; only live cards follow entity state.
        if (_slot >= 0 || !IoCManager.Resolve<IEntityManager>().TryGetComponent<DetailExaminableComponent>(_entity, out var details))
            return;

        var consents = (details.Erp, details.NonCon, details.Vore);
        if (_consents == consents)
            return;

        _consents = consents;
        _data.Number("erp", details.Erp).Number("noncon", details.NonCon).Number("vore", details.Vore);
        _panel.SetState("CharacterCard", _data.ToString());
    }

    public static void Open(EntityUid entity,string name,string flavor,string ooc,byte erp,byte nonCon,byte vore,int slot,string speciesName = "")
    {
        var existing = IoCManager.Resolve<IUserInterfaceManager>().WindowRoot.Children
            .OfType<CharacterCardWindow>().FirstOrDefault(window => !window.Disposed && window._entity == entity && window._slot == slot);
        if (existing != null)
        {
            existing.MoveToFront();
            return;
        }
        var window=new CharacterCardWindow(entity,name,speciesName,flavor,ooc,erp,nonCon,vore,slot);window.OpenCentered();
        var entities=IoCManager.Resolve<IEntityManager>();
        entities.System<HeadshotSystem>().Read(slot,slot<0?entities.GetNetEntity(entity):null,(bytes,mime,_,error)=>
        {
            if(window.Disposed)return;
            if(bytes.Length>0 && error.Length==0)
            {
                window._data.String("headshot","data:"+mime+";base64,"+Convert.ToBase64String(bytes));
                window._host.HasHeadshot=true;window._host.InvalidateArrange();
                window._panel.SetState("CharacterCard",window._data.ToString());
            }
        });
        entities.System<HeadshotSystem>().Gallery(slot, slot < 0 ? entities.GetNetEntity(entity) : null, gallery =>
        {
            if (window.Disposed || gallery.Error.Length > 0) return;
            foreach (var (id, index) in gallery.Active.Select((id, index) => (id, index)))
                Robust.Shared.Timing.Timer.Spawn((index + 1) * 350, () =>
                {
                    if (window.Disposed) return;
                    entities.System<HeadshotSystem>().Read(slot, slot < 0 ? entities.GetNetEntity(entity) : null, (bytes, mime, returnedId, error) =>
                    {
                        if (window.Disposed || error.Length > 0 || bytes.Length == 0 || returnedId != id) return;
                        window._headshots[id] = "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
                        window._data.Array("headshots", gallery.Active.Where(window._headshots.ContainsKey).Select(image => new TguiData().String("id", image).String("image", window._headshots[image])));
                        window._host.HasHeadshot = true; window._host.InvalidateArrange();
                        window._panel.SetState("CharacterCard", window._data.ToString());
                    }, id);
                });
        });
    }
    private sealed class CardHost : Container
    {
        private readonly TguiPanel _panel;private readonly Control _sprite;public bool HasHeadshot;
        public CardHost(TguiPanel panel,Control sprite){_panel=panel;_sprite=sprite;HorizontalExpand=VerticalExpand=true;AddChild(panel);AddChild(sprite);}
        protected override Vector2 MeasureOverride(Vector2 available){_panel.Measure(available);_sprite.Measure(new Vector2(256,256));return Vector2.Zero;}
        protected override Vector2 ArrangeOverride(Vector2 final)
        {
            _panel.Arrange(UIBox2.FromDimensions(Vector2.Zero,final));
            // Match CharacterCard.scss. Fill the viewport with 12px of breathing
            // room, including tall/wide species, rather than a fixed 3x scale.
            var belowHeadshot = HasHeadshot && !_panel.UsingNative;
            var height = Math.Clamp(final.Y - (belowHeadshot ? 426 : 98), 128, 256);
            var position = new Vector2(22, belowHeadshot ? 372 : 44);
            _sprite.Arrange(UIBox2.FromDimensions(position + new Vector2(12),new Vector2(232,height - 24)));
            return final;
        }
    }
}
