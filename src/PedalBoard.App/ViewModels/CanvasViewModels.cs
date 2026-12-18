using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PedalBoard.App.ViewModels;

// Placeholder canvas model for the starter: proves Nodify is wired up (pan, zoom,
// drag, connect). Build plan step 5 replaces these with real parts and wires
// backed by PedalBoard.Core.

public partial class ConnectorViewModel : ObservableObject
{
    public required string Title { get; init; }
    [ObservableProperty] Point _anchor;          // set by Nodify (OneWayToSource)
    [ObservableProperty] bool _isConnected;
}

public partial class PartViewModel : ObservableObject
{
    [ObservableProperty] string _title = "";
    [ObservableProperty] Point _location;
    public ObservableCollection<ConnectorViewModel> Inputs { get; } = [];
    public ObservableCollection<ConnectorViewModel> Outputs { get; } = [];
}

public class WireViewModel(ConnectorViewModel source, ConnectorViewModel target)
{
    public ConnectorViewModel Source { get; } = source;
    public ConnectorViewModel Target { get; } = target;
}

public partial class EditorViewModel : ObservableObject
{
    public ObservableCollection<PartViewModel> Parts { get; } = [];
    public ObservableCollection<WireViewModel> Wires { get; } = [];

    public EditorViewModel()
    {
        var input = new PartViewModel { Title = "Input (freqDefs)", Location = new Point(60, 120) };
        input.Outputs.Add(new ConnectorViewModel { Title = "in" });

        var circuit = new PartViewModel { Title = "Circuit (demo deck)", Location = new Point(320, 100) };
        circuit.Inputs.Add(new ConnectorViewModel { Title = "in" });
        circuit.Outputs.Add(new ConnectorViewModel { Title = "out" });

        var output = new PartViewModel { Title = "Output (speakers)", Location = new Point(600, 120) };
        output.Inputs.Add(new ConnectorViewModel { Title = "out" });

        Parts.Add(input); Parts.Add(circuit); Parts.Add(output);
        Connect(input.Outputs[0], circuit.Inputs[0]);
        Connect(circuit.Outputs[0], output.Inputs[0]);
    }

    void Connect(ConnectorViewModel a, ConnectorViewModel b)
    {
        a.IsConnected = b.IsConnected = true;
        Wires.Add(new WireViewModel(a, b));
    }
}
