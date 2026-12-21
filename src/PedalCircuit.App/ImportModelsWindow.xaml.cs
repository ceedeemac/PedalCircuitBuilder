using System.IO;
using System.Windows;
using Microsoft.Win32;
using PedalCircuit.App.ViewModels;

namespace PedalCircuit.App;

/// <summary>Imports diode, transistor, JFET and op-amp models from a SPICE model file. The view model does the work.</summary>
public partial class ImportModelsWindow : Window
{
    public ImportModelsWindow() => InitializeComponent();

    ImportModelsViewModel Model => (ImportModelsViewModel)DataContext;

    void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open a SPICE model file",
            Filter = "SPICE models (*.lib;*.mod;*.cir;*.txt;*.sub;*.spi;*.model)|*.lib;*.mod;*.cir;*.txt;*.sub;*.spi;*.model|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != true) return;
        try { Model.LoadFile(dialog.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Couldn't open the file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (await Model.ImportAsync() && Model.Problem.Length == 0) DialogResult = true;
    }
}
