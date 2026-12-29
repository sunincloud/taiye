using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Taiye.Desktop;

internal static class AppArt
{
    private static Bitmap Load(string name)
    {
        using var stream=AssetLoader.Open(new Uri("avares://Taiye/Assets/"+name));
        return new Bitmap(stream);
    }

    public static readonly Bitmap Mark=Load("Mark.png");
    public static readonly Bitmap Logo=Load("Logo.png");
    public static readonly Bitmap Writing=Load("Writing.png");
    public static readonly Bitmap Done=Load("Done.png");

    public static Image Picture(string name,IImage source,int size) => new()
    {
        Name=name, Source=source, Width=size, Height=size, Stretch=Stretch.Uniform
    };

    // Share one decoded sheet and lightweight source rectangles across all requests.
    private static readonly Lazy<IImage[]> Frames=new(()=>
    {
        var sheet=Load("Waiting.jpg");
        return Enumerable.Range(0,86).Select(i=>(IImage)new CroppedBitmap
        {
            Source=sheet, SourceRect=new PixelRect(i%10*96,i/10*96,96,96)
        }).ToArray();
    });

    public static IImage Waiting(long elapsedMs) => Frames.Value[elapsedMs/50 % Frames.Value.Length];
}
