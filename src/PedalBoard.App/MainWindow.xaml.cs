using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PedalBoard.App.ViewModels;
using PedalBoard.Core;

namespace PedalBoard.App;

/// <summary>
/// View-only glue: placing parts from the palette needs the canvas's viewport and the mouse
/// position in canvas coordinates, which only the view knows. The edit itself goes to the view model.
/// </summary>
public partial class MainWindow : Window
{
    Point _pressPoint;
    Button? _pressedButton;
    bool _dragged;

    public MainWindow() => InitializeComponent();

    EditorViewModel Editor => ((MainViewModel)DataContext).Editor;

    /// <summary>Click a palette button: place the part in the middle of what the canvas shows.</summary>
    void Palette_Click(object sender, RoutedEventArgs e)
    {
        if (_dragged) { _dragged = false; return; }   // the press became a drag, and the drop placed the part
        if (((FrameworkElement)sender).Tag is not PartKind kind) return;
        var size = CanvasEditor.ViewportSize;
        var centre = CanvasEditor.ViewportLocation + new Vector(size.Width / 2, size.Height / 2);
        Editor.AddPart(kind, centre);
        CanvasEditor.Focus();
    }

    void Palette_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressPoint = e.GetPosition(this);
        _pressedButton = sender as Button;
        _dragged = false;
    }

    /// <summary>Drag a palette button onto the canvas: place the part where it's dropped.</summary>
    void Palette_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        // One drag per press. Without this, a mouse move queued during the drag starts a second
        // DoDragDrop after the first ends, which drops at once and places a second part.
        if (e.LeftButton != MouseButtonState.Pressed || sender != _pressedButton ||
            sender is not Button { Tag: PartKind kind } button) return;
        var moved = e.GetPosition(this) - _pressPoint;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _pressedButton = null;
        _dragged = true;
        button.ReleaseMouseCapture();   // so the button doesn't also count this as a click
        DragDrop.DoDragDrop(button, new DataObject(typeof(PartKind), kind), DragDropEffects.Copy);
    }

    /// <summary>
    /// Delete removes the selected parts. Caught on the way down, because a pin that has
    /// keyboard focus (the last one wired) would otherwise take Delete as "remove this pin's wires".
    /// </summary>
    void Canvas_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || !Editor.Parts.Any(p => p.IsSelected)) return;
        Editor.DeleteSelectedCommand.Execute(null);
        e.Handled = true;
    }

    void WholeNote_Click(object sender, RoutedEventArgs e) => Plot.ShowAll();

    void Canvas_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(PartKind)) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Canvas_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(PartKind)) is not PartKind kind) return;
        var onScreen = e.GetPosition(CanvasEditor);
        var onCanvas = CanvasEditor.ViewportLocation + (Vector)onScreen / CanvasEditor.ViewportZoom;
        Editor.AddPart(kind, onCanvas);
        CanvasEditor.Focus();
        e.Handled = true;
    }
}
