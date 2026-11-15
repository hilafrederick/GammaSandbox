using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;

namespace GammaSandbox
{
    public partial class App : Application
    {
        public static void ApplyThemeVariant(ThemeVariant variant)
        {
            if (Current is not { } app) return;

            if (Dispatcher.UIThread.CheckAccess())
            {
                if (!Equals(app.RequestedThemeVariant, variant))
                {
                    app.RequestedThemeVariant = variant;
                }
            }
            else
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (Current is { } current && !Equals(current.RequestedThemeVariant, variant))
                    {
                        current.RequestedThemeVariant = variant;
                    }
                });
            }
        }

        public static void BindDynamicResource(Control target, AvaloniaProperty property, string resourceKey)
        {
            target.Bind(property, target.GetResourceObservable(resourceKey));
        }

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var window = new MainWindow();
                desktop.MainWindow = window;
                if (Program.GetStartupTemplatePath(desktop.Args) is { } path)
                    window.Opened += async (_, _) => await window.OpenSharedTemplateAtStartupAsync(path);
            }

            base.OnFrameworkInitializationCompleted();
        }
    }
}
