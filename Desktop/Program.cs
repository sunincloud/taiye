using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Taiye.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var folder=Taiye.Storage.DataDirectory.Open();
        var id=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(folder??"memory"));
        using var instance=new Mutex(true,"Taiye-"+Convert.ToHexString(id),out bool first);
        if(!first) return;
        App.StorageFolder=folder;
        AppBuilder.Configure<App>().UsePlatformDetect()
            .With(new X11PlatformOptions { EnableIme=true })
            .WithInterFont().StartWithClassicDesktopLifetime(args);
    }
}

public sealed class App : Application
{
    internal static string? StorageFolder { get; set; }

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentTheme());
        Resources["SystemAccentColor"]=Avalonia.Media.Color.Parse("#1479E8");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                { Timeout = TimeSpan.FromMinutes(3) };
            desktop.MainWindow = new MainWindow(StorageFolder, http,
                configDirectory: desktop.Args?.Contains("--dev-config")==true ? Environment.CurrentDirectory : null);
            desktop.Exit += (_, _) => http.Dispose();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
