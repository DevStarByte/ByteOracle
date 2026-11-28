using Avalonia.Controls;
using Avalonia.Interactivity;
using ByteOracle.Desktop.ViewModels.Records;

namespace ByteOracle.Desktop.Views.Records;

public sealed partial class ProfileFields : UserControl
{
    /// <summary>Below this width the sections stack in one column so values keep a readable width.</summary>
    private const double TwoColumnWidth = 760;

    public ProfileFields()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width >= TwoColumnWidth);
    }

    private void Arrange(bool twoColumns)
    {
        Grid.SetColumn(RightColumn, twoColumns ? 2 : 0);
        Grid.SetRow(RightColumn, twoColumns ? 0 : 1);
        Sheet.ColumnDefinitions[1].Width = new GridLength(twoColumns ? 32 : 0);
        Sheet.ColumnDefinitions[2].Width = twoColumns ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
    }

    private void OnValueFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: FieldValueViewModel value })
        {
            value.IsEditing = true;
        }
    }

    private void OnValueBlur(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: FieldValueViewModel value })
        {
            value.IsEditing = false;
        }
    }

    /// <summary>A row added with "Add another" takes the keyboard focus.</summary>
    private void OnValueLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: FieldValueViewModel { FocusRequested: true } value } box)
        {
            value.FocusRequested = false;
            box.Focus();
        }
    }
}
