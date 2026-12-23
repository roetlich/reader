using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Pace.Core;

namespace Pace.Android;

[Application]
public sealed class PaceApplication(nint handle, JniHandleOwnership ownership)
    : AvaloniaAndroidApplication<App>(handle, ownership)
{
    protected override AppBuilder CreateAppBuilder() => AppBuilder.Configure(() => new App
    {
        Store = new PreferencesStore(GetSharedPreferences("pace", FileCreationMode.Private)!),
        Motion = new AndroidMotion(this)
    }).UseAndroid().WithInterFont();

    private sealed class PreferencesStore(ISharedPreferences preferences) : SettingsStore
    {
        protected override string? Read() => preferences.GetString("settings", null);
        protected override void Write(string json) => preferences.Edit()!.PutString("settings", json)!.Apply();
    }
}

[Activity(Label = "Pace", Theme = "@style/PaceTheme", Icon = "@drawable/icon", MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity
{
    protected override void OnPause()
    {
        (Avalonia.Application.Current as App)?.Pause();
        base.OnPause();
    }
}
