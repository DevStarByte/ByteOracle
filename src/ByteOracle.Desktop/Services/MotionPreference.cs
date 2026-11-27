namespace ByteOracle.Desktop.Services;

/// <summary>
/// App-wide "reduce motion" switch. Avalonia exposes no OS accessibility setting for this, so
/// ByteOracle offers its own toggle; animated controls and XAML animations both honour it.
/// </summary>
public static class MotionPreference
{
    private static bool _reduced;

    public static event EventHandler? Changed;

    public static bool Reduced
    {
        get => _reduced;
        set
        {
            if (_reduced == value)
            {
                return;
            }

            _reduced = value;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }
}
