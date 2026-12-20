using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PedalCircuit.Core;

namespace PedalCircuit.App.ViewModels;

/// <summary>One outside pin in the Save as block dialog: its name and side can be changed.</summary>
public partial class PortRowViewModel : ObservableObject
{
    readonly SaveBlockViewModel _owner;

    public PortRowViewModel(SaveBlockViewModel owner, PortDraft draft)
    {
        _owner = owner;
        Draft = draft;
        _name = draft.Name;
        _side = draft.Side;
    }

    public PortDraft Draft { get; }

    public string Connects => Draft.Connects;

    [ObservableProperty] string _name;
    partial void OnNameChanged(string value) => _owner.Revalidate();

    [ObservableProperty] PortSide _side;
}

/// <summary>
/// The Save as block dialog: the block's name and description, its outside pins (one per wire
/// that leaves the selection, plus the IN and OUT marks), and whether to swap the selection for it.
/// </summary>
public partial class SaveBlockViewModel : ObservableObject
{
    public SaveBlockViewModel(BlockPlan plan, IEnumerable<string> existingNames)
    {
        Plan = plan;
        _existing = existingNames.ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        foreach (var d in plan.Ports) Ports.Add(new PortRowViewModel(this, d));
        Revalidate();
    }

    readonly HashSet<string> _existing;

    public BlockPlan Plan { get; }

    public ObservableCollection<PortRowViewModel> Ports { get; } = [];

    public IReadOnlyList<PortSide> Sides { get; } = Enum.GetValues<PortSide>();

    public string Summary => $"{Plan.Parts.Count} part{(Plan.Parts.Count == 1 ? "" : "s")}: " +
                             string.Join(", ", Plan.Parts.Where(p => p is not Ground).Select(p => p.RefDes)) +
                             (Plan.GroundPins.Count > 0 ? ". Pins wired to ground get a ground inside the block." : "");

    [ObservableProperty] string _blockName = "";
    partial void OnBlockNameChanged(string value) => Revalidate();

    [ObservableProperty] string _description = "";

    /// <summary>Swap the selected parts for the new block, wired the same way.</summary>
    [ObservableProperty] bool _replaceSelection = true;

    /// <summary>What has to be fixed before the block can be saved. Empty when it can.</summary>
    [ObservableProperty] string _problem = "";

    /// <summary>A gentle note when a block of this name is already saved.</summary>
    [ObservableProperty] string _note = "";

    public bool CanSave => Problem.Length == 0;

    internal void Revalidate()
    {
        var names = Ports.Select(p => p.Name.Trim()).ToList();
        Problem =
            string.IsNullOrWhiteSpace(BlockName) ? "Give the block a name, such as Tone stack." :
            Ports.Count == 0 ? "No wires leave the selected parts, so the block would have no pins. Wire them in, or mark IN and OUT on them, first." :
            names.Any(n => n.Length == 0) ? "Every pin needs a name." :
            names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } dup ? $"Two pins are named {dup.Key}. Each pin needs its own name." :
            "";
        Note = _existing.Contains(BlockName.Trim()) ? $"A block named {BlockName.Trim()} is already saved. Saving replaces it." : "";
        OnPropertyChanged(nameof(CanSave));
    }

    /// <summary>Copies the dialog's names and sides into the plan, for <see cref="BlockMaker.Build"/>.</summary>
    public void Apply()
    {
        foreach (var row in Ports)
        {
            row.Draft.Name = row.Name.Trim();
            row.Draft.Side = row.Side;
        }
    }
}
