using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ByteOracle.Desktop.Localization;
using ByteOracle.Desktop.ViewModels.Records;

namespace ByteOracle.Desktop.Views.Records;

/// <summary>Reference code, save indicator and record actions. Wired in code to keep both pages identical.</summary>
public sealed partial class RecordHeader : UserControl
{
    public static readonly StyledProperty<RecordDetailViewModel?> RecordProperty =
        AvaloniaProperty.Register<RecordHeader, RecordDetailViewModel?>(nameof(Record));

    public static readonly StyledProperty<ICommand?> PinCommandProperty =
        AvaloniaProperty.Register<RecordHeader, ICommand?>(nameof(PinCommand));

    public static readonly StyledProperty<ICommand?> ArchiveCommandProperty =
        AvaloniaProperty.Register<RecordHeader, ICommand?>(nameof(ArchiveCommand));

    public static readonly StyledProperty<ICommand?> DeleteCommandProperty =
        AvaloniaProperty.Register<RecordHeader, ICommand?>(nameof(DeleteCommand));

    public static readonly StyledProperty<object?> MiddleContentProperty =
        AvaloniaProperty.Register<RecordHeader, object?>(nameof(MiddleContent));

    public RecordHeader()
    {
        InitializeComponent();
        PinButton.Click += (_, _) => PinCommand?.Execute(null);
        ArchiveButton.Click += (_, _) => ArchiveCommand?.Execute(null);
        DeleteButton.Click += (_, _) => DeleteCommand?.Execute(null);
        Loc.Instance.CultureChanged += (_, _) => Refresh();
    }

    public RecordDetailViewModel? Record { get => GetValue(RecordProperty); set => SetValue(RecordProperty, value); }

    public ICommand? PinCommand { get => GetValue(PinCommandProperty); set => SetValue(PinCommandProperty, value); }

    public ICommand? ArchiveCommand { get => GetValue(ArchiveCommandProperty); set => SetValue(ArchiveCommandProperty, value); }

    public ICommand? DeleteCommand { get => GetValue(DeleteCommandProperty); set => SetValue(DeleteCommandProperty, value); }

    public object? MiddleContent { get => GetValue(MiddleContentProperty); set => SetValue(MiddleContentProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == RecordProperty)
        {
            if (change.OldValue is INotifyPropertyChanged old)
            {
                old.PropertyChanged -= OnRecordChanged;
            }

            if (change.NewValue is INotifyPropertyChanged now)
            {
                now.PropertyChanged += OnRecordChanged;
            }

            Refresh();
        }
        else if (change.Property == MiddleContentProperty)
        {
            Middle.Content = change.NewValue;
        }
    }

    private void OnRecordChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (Record is not { } r)
        {
            return;
        }

        RefText.Text = r.RefCode;
        SaveText.Text = r.SaveLabel;
        var failed = r.SaveState == SaveState.Failed;
        SaveIcon.Kind = failed ? "triangle-alert" : r.SaveState == SaveState.Saved ? "check" : "clock";
        SaveIcon.Foreground = Brush(failed ? "Danger" : "TextMuted");
        PinIcon.Kind = r.IsPinned ? "pin-off" : "pin";
        PinIcon.Foreground = Brush(r.IsPinned ? "Accent" : "TextSecondary");
        ToolTip.SetTip(PinButton, Loc.Get(r.IsPinned ? "Record.Unpin" : "Record.Pin"));
        ArchiveIcon.Kind = r.IsArchived ? "archive-restore" : "archive";
        ToolTip.SetTip(ArchiveButton, Loc.Get(r.IsArchived ? "Record.Restore" : "Record.Archive"));
    }

    /// <summary>Theme brush; also works while the header is detached from the window (resources then come from the app).</summary>
    private IBrush? Brush(string key) =>
        this.TryFindResource(key, out var local) && local is IBrush brush
            ? brush
            : Avalonia.Application.Current?.TryFindResource(key, out var global) == true ? global as IBrush : null;
}
