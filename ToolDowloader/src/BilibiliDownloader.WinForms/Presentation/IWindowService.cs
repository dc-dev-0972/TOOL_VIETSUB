namespace BilibiliDownloader.WinForms.Presentation;

public interface IWindowService
{
    Task ShowChannelDownloadsAsync(
        IWin32Window owner,
        string? channelInput = null,
        bool scanImmediately = false);
    Task ShowSettingsAsync(IWin32Window owner);
    Task ShowHistoryAsync(IWin32Window owner);
    void ShowAbout(IWin32Window owner);
}
