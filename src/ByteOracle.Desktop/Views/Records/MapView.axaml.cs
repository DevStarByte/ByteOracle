using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ByteOracle.Desktop.ViewModels.Records;

namespace ByteOracle.Desktop.Views.Records;

public sealed partial class MapView : UserControl
{
    public MapView()
    {
        InitializeComponent();
        Map.MarkerActivated += async (_, id) =>
        {
            if (DataContext is MapViewModel vm)
            {
                await vm.OpenAsync(id);
            }
        };
        Map.MapClicked += async (_, at) =>
        {
            if (DataContext is MapViewModel vm)
            {
                await vm.MapClickedAsync(at.Latitude, at.Longitude);
            }
        };
    }

    private void OnZoomIn(object? sender, RoutedEventArgs e) => Press(Key.Add);

    private void OnZoomOut(object? sender, RoutedEventArgs e) => Press(Key.Subtract);

    private void OnFit(object? sender, RoutedEventArgs e) => Press(Key.D0);

    private void Press(Key key) => Map.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = key, Source = Map });
}
