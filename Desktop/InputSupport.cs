namespace Taiye.Desktop;

// UI-thread state: a cancelled session still owns the device until disposal finishes.
internal sealed class CameraIntent
{
    public bool Enabled { get; set; }
    public bool Collapsed { get; set; }
    public bool ShouldRun => Enabled && !Collapsed;
    private bool acquired;

    public bool TryAcquire()
    {
        if (acquired || !ShouldRun) return false;
        return acquired = true;
    }

    public void Release() => acquired = false;
}

internal static class SubmitKeys
{
    public static bool ShouldSubmit(bool modified, string? preedit) =>
        !modified && string.IsNullOrEmpty(preedit);
}
