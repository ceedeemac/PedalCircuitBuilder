using System.Windows;

namespace PedalCircuit.App;

/// <summary>Asks for a new block's name, description and pin names. The view model holds the answers.</summary>
public partial class SaveBlockWindow : Window
{
    public SaveBlockWindow() => InitializeComponent();

    void Save_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
