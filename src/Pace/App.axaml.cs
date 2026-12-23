using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
using Pace.Core;
using Pace.Views;

namespace Pace;

public partial class App : Application
{
    public SettingsStore? Store { get; init; }
    public IMotionSource? Motion { get; init; }
    public Uri? WebBase { get; init; }
    public bool MobileLayout { get; init; } = OperatingSystem.IsAndroid();
    private MainView? _view;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        MainView CreateView() => _view = new MainView();
        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                using (var icon = AssetLoader.Open(new Uri("avares://Pace/Assets/Icon.png")))
                {
                    desktop.MainWindow = new Window
                    {
                        Title = "Pace",
                        Width = 940,
                        Height = 760,
                        MinWidth = 320,
                        MinHeight = 400,
                        WindowStartupLocation = WindowStartupLocation.CenterScreen,
                        Background = Brush.Parse("#FBFAF6"),
                        Icon = new WindowIcon(icon),
                        Content = CreateView()
                    };
                }
                desktop.MainWindow.Deactivated += (_, _) => Pause();
                break;
            case IActivityApplicationLifetime android:
                android.MainViewFactory = CreateView;
                break;
            case ISingleViewApplicationLifetime browser:
                browser.MainView = CreateView();
                break;
        }
        base.OnFrameworkInitializationCompleted();
    }

    public void Pause() => _view?.Pause();
}
