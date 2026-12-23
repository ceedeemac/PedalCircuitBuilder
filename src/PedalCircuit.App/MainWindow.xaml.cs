using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PedalCircuit.App.ViewModels;
using PedalCircuit.Core;

namespace PedalCircuit.App;

/// <summary>
/// View-only glue: placing parts from the palette needs the canvas's viewport and the mouse
/// position in canvas coordinates, which only the view knows. The edit itself goes to the view model.
/// </summary>
public partial class MainWindow : Window
{
    Point _pressPoint;
    Button? _pressedButton;
    bool _dragged;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            // Fit once the new parts have been measured, or the canvas would fit to the old ones.
            if (e.NewValue is MainViewModel vm)
                vm.DrawingReplaced += (_, _) => Dispatcher.BeginInvoke(
                    () => CanvasEditor.FitToScreen(), System.Windows.Threading.DispatcherPriority.Loaded);
        };
    }

    /// <summary>True while a message or dialog is open over the window. Windows turns the window off until it closes.</summary>
    public bool IsBlockedByDialog => !IsWindowEnabled(new System.Windows.Interop.WindowInteropHelper(this).Handle);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool IsWindowEnabled(IntPtr window);

    /// <summary>Shows a circuit from the user's AI, and brings the window up if it was minimized.</summary>
    public AppReply ShowFromAi(MainViewModel vm, Circuit circuit)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        var reply = vm.ShowFromAi(circuit);
        Activate();   // Windows may only flash the taskbar button, as another app has the focus
        return reply;
    }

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

    /// <summary>Right-click a block in the palette, Remove: the menu item's DataContext is the block's palette entry.</summary>
    void RemoveBlock_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is PartKind kind)
            ((MainViewModel)DataContext).DeleteBlockCommand.Execute(kind);
    }

    void WholeNote_Click(object sender, RoutedEventArgs e) => Plot.ShowAll();

    /// <summary>Closing with unsaved changes asks whether to save them first.</summary>
    void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm && !vm.ConfirmDiscard()) e.Cancel = true;
    }

    // ----- Wire bends -----

    /// <summary>On a wire with bends: Alt+click deletes it, double-click adds a bend where it was clicked.</summary>
    void BentWire_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: WireViewModel wire } path) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            Editor.RemoveWireCommand.Execute(wire);
            e.Handled = true;
        }
        else if (e.ClickCount == 2)
        {
            // The path sits at the canvas origin, so a point on it is a point on the canvas.
            Editor.AddBend(wire, e.GetPosition(path));
            e.Handled = true;
        }
    }

    void Bend_DragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e) =>
        Editor.IsDragging = true;

    void Bend_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not BendViewModel bend) return;
        // A Thumb reports how far the pointer is from where it grabbed the handle, measured from
        // where the handle is now. The handle only moves when the bend snaps to the next grid point.
        Editor.MoveBend(bend, BendViewModel.LocationOf(bend.Point) + new Vector(e.HorizontalChange, e.VerticalChange));
    }

    void Bend_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e) =>
        Editor.IsDragging = false;

    /// <summary>Double-click a bend to remove it.</summary>
    void Bend_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || ((FrameworkElement)sender).DataContext is not BendViewModel bend) return;
        Editor.RemoveBend(bend);
        e.Handled = true;
    }

    void Label_DragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e) =>
        Editor.IsDragging = true;

    void Label_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not PartViewModel part) return;
        // As with bends, the label only moves when it snaps to the next grid point.
        Editor.MoveLabel(part, part.LabelCentre + new Vector(e.HorizontalChange, e.VerticalChange));
    }

    void Label_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e) =>
        Editor.IsDragging = false;

    /// <summary>Double-click a label to put it back in its default spot.</summary>
    void Label_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || ((FrameworkElement)sender).DataContext is not PartViewModel part) return;
        Editor.ResetLabel(part);
        e.Handled = true;
    }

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
