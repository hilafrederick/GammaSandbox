using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace GammaSandbox
{
    public partial class App : Application
    {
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
