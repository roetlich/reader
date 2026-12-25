using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Browser;
using Pace.Core;

[assembly: SupportedOSPlatform("browser")]

namespace Pace.Browser;

internal static partial class Program
{
    public static Task Main()
    {
        OnBackground(() => (Application.Current as App)?.Pause());
        return AppBuilder.Configure(() => new App
        {
            Store = new BrowserStore(),
            Motion = new BrowserMotion(),
            MobileLayout = MobileLayout(),
            WebBase = new Uri(PageBase())
        })
            .WithInterFont()
            .StartBrowserAppAsync("out", new BrowserPlatformOptions
            {
                // A plain file input also works when the browser exposes the file
                // system picker API but disallows opening it in this context.
                PreferFileDialogPolyfill = true
            });
    }

    [JSImport("globalThis.pace.onBackground")]
    private static partial void OnBackground([JSMarshalAs<JSType.Function>] Action pause);

    [JSImport("globalThis.pace.mobileLayout")]
    private static partial bool MobileLayout();

    [JSImport("globalThis.pace.pageBase")]
    private static partial string PageBase();

    [JSImport("globalThis.localStorage.getItem")]
    private static partial string? GetItem(string key);

    [JSImport("globalThis.localStorage.setItem")]
    private static partial void SetItem(string key, string json);

    private sealed class BrowserStore : SettingsStore
    {
        private const string Key = "pace.settings";

        protected override string? Read()
        {
            try { return GetItem(Key); }
            catch (JSException ex) { throw new IOException("Local storage unavailable", ex); }
        }

        protected override void Write(string json)
        {
            try { SetItem(Key, json); }
            catch (JSException ex) { throw new IOException("Local storage unavailable", ex); }
        }
    }
}
