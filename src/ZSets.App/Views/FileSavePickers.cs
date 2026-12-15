using Windows.Storage.Pickers;
using ZSets.App.ViewModels;

namespace ZSets.App.Views;

/// <summary>A zip <see cref="FileSavePicker"/> tied to the window (the app is unpackaged).</summary>
/// <param name="windowHandle">The window's handle.</param>
internal sealed class ZipSavePicker(Func<nint> windowHandle) : IFileSavePicker
{
    public async Task<string?> PickAsync(string suggestedName)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.Desktop, SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedName) };
        picker.FileTypeChoices.Add("Zip archive", [".zip"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle());
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }
}
