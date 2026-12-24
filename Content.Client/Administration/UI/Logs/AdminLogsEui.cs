using System.Linq;
using Content.Client.Eui;
using Content.Shared.Administration.Logs;
using Content.Shared.Eui;
using JetBrains.Annotations;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using static Content.Shared.Administration.Logs.AdminLogsEuiMsg;

namespace Content.Client.Administration.UI.Logs;

[UsedImplicitly]
public sealed partial class AdminLogsEui : BaseEui
{
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IUserInterfaceManager _uiManager = default!;

    public AdminLogsEui()
    {
        LogsWindow = new AdminLogsWindow();
        LogsWindow.OnClose += OnCloseWindow;
        LogsControl = LogsWindow.Logs;

        LogsControl.RefreshRequested += RequestLogs;
        LogsControl.ItemRequested += request => SendMessage(request);
        LogsControl.ItemReview += (entity, at) => SendMessage(new ReviewLog(LogsControl.SelectedRoundId, at, default, entity));
        LogsControl.LogSearch.OnTextEntered += _ => RequestLogs();
        LogsControl.RefreshButton.OnPressed += _ => RequestLogs();
        LogsControl.NextButton.OnPressed += _ => NextLogs();
        LogsControl.PopOutButton.OnPressed += _ => PopOut();
        LogsControl.ReviewButton.OnPressed += _ => SendMessage(new ReviewLog(LogsControl.SelectedRoundId,
            0, LogsControl.SelectedPlayers.Count == 1 ? LogsControl.SelectedPlayers.First() : default));
        LogsControl.Review += log => SendMessage(new ReviewLog(LogsControl.SelectedRoundId,
            new DateTimeOffset(DateTime.SpecifyKind(log.Date, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            log.Players.FirstOrDefault()));
    }

    private WindowRoot? Root { get; set; }

    private IClydeWindow? ClydeWindow { get; set; }

    private AdminLogsWindow? LogsWindow { get; set; }

    private AdminLogsControl LogsControl { get; }

    private bool FirstState { get; set; } = true;

    private void OnRequestClosed(WindowRequestClosedEventArgs args)
    {
        SendMessage(new CloseEuiMessage());
    }

    private void OnCloseWindow()
    {
        if (ClydeWindow == null)
            SendMessage(new CloseEuiMessage());
    }

    private int _revision, _playerRound;

    private void RequestLogs()
    {
        if (FirstState || LogsControl.SelectedRoundId <= 0) return;
        LogsControl.BeginSearch();
        _revision++;
        if (LogsControl.Search.Length > 512)
        {
            LogsControl.LogStatus.Text = "До 512 символов";
            return;
        }
        var differentRound = _playerRound != LogsControl.SelectedRoundId;
        var all = differentRound || LogsControl.AllPlayersSelected;
        var request = new LogsRequest(
            LogsControl.SelectedRoundId,
            LogsControl.Search,
            LogsControl.SelectedTypes.ToHashSet(),
            LogsControl.SelectedImpacts.ToHashSet(),
            null,
            null,
            all || LogsControl.SelectedPlayers.Count != 0,
            all && LogsControl.IncludeNonPlayerLogs ? null : LogsControl.SelectedPlayers.ToArray(),
            null,
            LogsControl.IncludeNonPlayerLogs,
            DateOrder.Descending) { Revision = _revision };

        SendMessage(request);
    }

    private void NextLogs()
    {
        LogsControl.NextButton.Disabled = true;
        var request = new NextLogsRequest { Revision = _revision };
        SendMessage(request);
    }

    private void PopOut()
    {
        if (LogsWindow == null)
        {
            return;
        }

        var monitor = _clyde.EnumerateMonitors().First();

        ClydeWindow = _clyde.CreateWindow(new WindowCreateParameters
        {
            Maximized = false,
            Title = "Admin Logs",
            Monitor = monitor,
            Width = 1100,
            Height = 400
        });

        LogsControl.Orphan();
        LogsWindow.Dispose();
        LogsWindow = null;

        ClydeWindow.RequestClosed += OnRequestClosed;
        ClydeWindow.DisposeOnClose = true;

        Root = _uiManager.CreateWindowRoot(ClydeWindow);
        Root.AddChild(LogsControl);

        LogsControl.PopOutButton.Disabled = true;
        LogsControl.PopOutButton.Visible = false;
    }

    public override void HandleState(EuiStateBase state)
    {
        var s = (AdminLogsEuiState) state;

        if (s.IsLoading)
        {
            return;
        }

        LogsControl.SetCurrentRound(s.RoundId);
        LogsControl.SetReview(s.CanReview);
        if (!FirstState && s.PlayerRound != LogsControl.SelectedRoundId) return;
        if (_playerRound != s.PlayerRound)
        {
            _playerRound = s.PlayerRound;
            LogsControl.PlayersContainer.RemoveAllChildren();
        }
        LogsControl.SetPlayers(s.Players);
        LogsControl.UpdateCount(round: s.RoundLogs);

        if (!FirstState)
        {
            return;
        }

        FirstState = false;
        if (s.InitialPlayer is { } player)
            LogsControl.SelectPlayer(player);
        LogsControl.SetRoundSpinBox(s.RoundId);
        if (s.InitialEntity > 0) LogsControl.OpenItem(s.InitialEntity, s.InitialInventory);
        else RequestLogs();
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);

        switch (msg)
        {
            case ItemLogResult result:
                LogsControl.ShowItemResult(result);
                break;
            case NewLogs newLogs when newLogs.Revision == _revision:
                LogsControl.LogStatus.Text = newLogs.Error;
                if (newLogs.Replace)
                {
                    LogsControl.SetLogs(newLogs.Logs);
                }
                else
                {
                    LogsControl.AddLogs(newLogs.Logs);
                }

                LogsControl.NextButton.Disabled = !newLogs.HasNext;
                break;

            case SetLogFilter setLogFilter:
                if (setLogFilter.Search != null)
                    LogsControl.LogSearch.SetText(setLogFilter.Search);

                if (setLogFilter.Types != null)
                    LogsControl.SetTypesSelection(setLogFilter.Types, setLogFilter.InvertTypes);
                RequestLogs();

                break;
        }
    }

    public override void Opened()
    {
        base.Opened();

        LogsWindow?.OpenCentered();
    }

    public override void Closed()
    {
        base.Closed();

        if (ClydeWindow != null)
        {
            ClydeWindow.RequestClosed -= OnRequestClosed;
        }

        LogsControl.Dispose();
        LogsWindow?.Dispose();
        Root?.Dispose();
        ClydeWindow?.Dispose();
    }
}
