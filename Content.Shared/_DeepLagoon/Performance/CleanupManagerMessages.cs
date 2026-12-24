using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._DeepLagoon.Performance;

[Serializable, NetSerializable]
public enum CleanupAction : byte { Preview, Apply, Stop, Undo, Select, Page, Settings, Keep, Destination, History }

[Serializable, NetSerializable]
public sealed class CleanupRequest(CleanupAction action) : EuiMessageBase
{
    public CleanupAction Action = action;
    public string Id = ""; // Operation id, or category key for Preview.
    public string Text = ""; // Search, or entity id for Keep/Destination.
    public string Route = "";
    public int Page;
    public bool Blocked;
    public bool Evacuate;
    public bool Orphans;
    public bool Confirm;
}

[Serializable, NetSerializable]
public sealed record CleanupCategory(string Key, string Name, bool Confirm);

[Serializable, NetSerializable]
public sealed record CleanupSummary(string Id, string Category, string Owner, string Phase, string Progress,
    string Result, string Comparison, double Started, double Submitted, double Finished, bool HasDetails);

[Serializable, NetSerializable]
public sealed class CleanupManagerState : EuiStateBase
{
    public int Round;
    public bool CanManage;
    public string Message = "";
    public int Online;
    public double TickBudgetMs;
    public double Now; // seconds, same clock as samples
    public PerformanceMonitorSample[] Samples = []; // append deltas, reset on round change
    public CleanupCategory[] Categories = [];
    public CleanupSummary? Active;
    public CleanupSummary? Selected;
    public string Mode = ""; // Selected category key
    public string[] Queues = [];
    public string Services = "";
    public string Settings = "";
    public string[] Routes = [];
    public string[] Rows = [];
    public string[] Risks = [];
    public string Reasons = "";
    public int Page, Pages, HistoryPage, HistoryPages; // pages zero-based, size 30
    public bool Blocked;
    public string Search = "";
    public CleanupSummary[] History = [];
    public int Count, Early, Containers, Contents, Passengers, Orphans;
    public bool EvacuateEnabled, OrphansEnabled;
    public bool CanApply, CanUndo, CanStop, RequiresConfirmation;
    public int ValidSeconds;
}
