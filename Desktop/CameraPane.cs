using SkiaSharp;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Controls.Presenters;
using Avalonia.VisualTree;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Taiye.Storage;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly Image preview=new() { Stretch=Stretch.Uniform };
    private readonly TextBlock device=Label("正在连接摄像头…",16,Ink,FontWeight.Medium);
    private readonly TextBlock status=Label("摄像头",13,Ink,FontWeight.Medium);
    private readonly Border dot=Card(null,4,Brush("#98A0AC"));
    private readonly Viewfinder finder=new();
    private Button shutter=null!, cameraAction=null!;
    private readonly CameraIntent cameraIntent=new();
    private StackPanel placeholder=null!;
    private Bitmap? previewBitmap;
    private byte[]? frame;
    private string? attachment;
    private CancellationTokenSource? cameraCts;
    private int scheduled;

    private Control CameraPane()
    {
        dot.Width=dot.Height=7;dot.VerticalAlignment=VerticalAlignment.Center;
        var badge=Card(Row(7,dot,status),16,Brush("#DFFFFFFF"));badge.Padding=new(12,7);
        badge.HorizontalAlignment=HorizontalAlignment.Left; badge.VerticalAlignment=VerticalAlignment.Top;
        badge.Margin=new(18);
        Closed+=(_,_)=> { cameraIntent.Enabled=false; cameraCts?.Cancel(); };
        var lens=Card(Icon("off",31,Brush("#687589"),1.5),22,Brush("#DFFFFFFF"),"0 3 10 0 #0F102748");
        lens.Width=lens.Height=62;lens.Center();
        var retry=ButtonOf(Row(5,Icon("retry",14,Blue),Label("重新检测",13,Blue)),StartCamera,"","Retry");
        placeholder=Col(10,lens,device.Center(),retry.Center());placeholder.VerticalAlignment=VerticalAlignment.Center;
        placeholder.Center();
        shutter=ButtonOf(Card(null,24,White),TakePhoto,"拍照","Shutter");
        shutter.Width=shutter.Height=58;shutter.CornerRadius=new(30);shutter.Padding=new(3);
        shutter.HorizontalContentAlignment=HorizontalAlignment.Stretch;shutter.VerticalContentAlignment=VerticalAlignment.Stretch;
        shutter.BorderThickness=new(2);shutter.BorderBrush=White;shutter.IsEnabled=false;
        var ring=Card(shutter,30,Brush("#5B738298"),"0 3 10 0 #1D1D3452");
        var upload=IconButton("photo","从本地上传",Import);
        cameraAction=IconButton("camera","开启或关闭摄像头",ToggleCamera);
        foreach(var button in new[]{upload,cameraAction})
        { button.Background=Brush("#EFFFFFFF"); button.Width=button.Height=40;button.CornerRadius=new(20); }
        var controls=Row(28,upload,ring,cameraAction).Center();controls.VerticalAlignment=VerticalAlignment.Bottom;
        controls.Margin=new(0,0,0,24);
        var panel=Card(new Grid {Children={finder,preview,placeholder,badge,controls}},24);
        panel.Background=new LinearGradientBrush {StartPoint=new RelativePoint(0,0,RelativeUnit.Relative),
            EndPoint=new RelativePoint(1,1,RelativeUnit.Relative),
            GradientStops=[new GradientStop(Color.Parse("#F3F6FA"),0),new GradientStop(Color.Parse("#E7EDF5"),1)]};
        panel.Margin=new(0);panel.ClipToBounds=true;
        return panel;
    }

    private void BindSubmitKeys()
    {
        InputMethod.SetIsInputMethodEnabled(input,true);
        input.AddHandler(KeyDownEvent,(_,e)=>
        {
            if(e.Key!=Key.Enter || overlay.IsVisible) return;
            var presenter=input.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();
            if(!SubmitKeys.ShouldSubmit(e.KeyModifiers!=KeyModifiers.None,presenter?.PreeditText)) return;
            e.Handled=true;
            if(request==null && send.IsEnabled) Submit();
        },Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private void SetCameraCollapsed(bool collapsed)
    {
        if(cameraIntent.Collapsed==collapsed) return;
        cameraIntent.Collapsed=collapsed;
        if(!cameraIntent.Enabled) return;
        if(collapsed) { cameraCts?.Cancel(); CameraState("摄像头已关闭"); }
        else StartCamera();
    }

    private void CameraState(string text)
    {
        frame=null;shutter.IsEnabled=false;device.Text=text;ToolTip.SetTip(device,null);
        preview.Source=null;previewBitmap?.Dispose(); previewBitmap=null;
        placeholder.IsVisible=finder.IsVisible=true;
        dot.Background=Brush("#98A0AC");status.Text="摄像头";
        cameraAction.Content=Icon("camera");
    }

    private void ToggleCamera()
    {
        if(!cameraIntent.Enabled) StartCamera();
        else { cameraIntent.Enabled=false; cameraCts?.Cancel(); CameraState("摄像头已关闭"); }
    }

    private async void StartCamera()
    {
        cameraIntent.Enabled=true;
        if(!cameraIntent.TryAcquire()) return;
        CameraState("正在连接摄像头…");
        using var source=new CancellationTokenSource();cameraCts=source;
        try
        {
            await using var capture=new Taiye.Camera.Capture();
            await capture.RunAsync(bytes=>
            {
                if(Interlocked.Exchange(ref scheduled,1)!=0) return;
                Dispatcher.UIThread.Post(()=>
                {
                    try
                    {
                        if(source!=cameraCts || source.IsCancellationRequested) return;
                        var next=new Bitmap(new MemoryStream(bytes));
                        frame=bytes;preview.Source=next;previewBitmap?.Dispose();previewBitmap=next;
                        shutter.IsEnabled=true; placeholder.IsVisible=finder.IsVisible=false;
                        if(status.Text!="取景中")
                        {status.Text="取景中";dot.Background=Brush("#23B862");cameraAction.Content=Icon("off");}
                    }
                    catch {cameraIntent.Enabled=false;source.Cancel(); CameraState("无法显示摄像头画面");}
                    finally {Interlocked.Exchange(ref scheduled,0);}
                },DispatcherPriority.Background);
            },source.Token);
        }
        catch(OperationCanceledException) when(source.IsCancellationRequested) { }
        catch(InvalidOperationException ex)
        {
            if(source.IsCancellationRequested) return;
            cameraIntent.Enabled=false;
            CameraState("未识别到摄像头");ToolTip.SetTip(device,ex.Message);
        }
        finally
        {
            cameraCts=null;
            cameraIntent.Release();
            if(source.IsCancellationRequested && cameraIntent.ShouldRun) StartCamera();
        }
    }
    private void TakePhoto()
    {
        if(frame is { } bytes) {Attach("data:image/jpeg;base64,"+Convert.ToBase64String(bytes));RevealChat();input.Focus();}
    }
    private async void Import()
    {
        try
        {
            var files=await StorageProvider.OpenFilePickerAsync(new() { Title="上传题目图片",
                FileTypeFilter=[new Avalonia.Platform.Storage.FilePickerFileType("图片") { Patterns=["*.png","*.jpg","*.jpeg","*.webp"] }] });
            if(files.Count==0) return;
            await using var stream=await files[0].OpenReadAsync();
            Attach(await Task.Run(()=>ImageData(stream)));RevealChat();input.Focus();
        }
        catch {Notify("图片无法读取，请选择 15 MB 以内的 JPG、PNG 或 WebP");}
    }
    public static string ImageData(Stream stream)
    {
        if(stream.CanSeek && stream.Length>15*1024*1024) throw new InvalidDataException();
        using var codec=SKCodec.Create(stream)??throw new InvalidDataException();
        if((long)codec.Info.Width*codec.Info.Height>48000000) throw new InvalidDataException();
        using var decoded=SKBitmap.Decode(codec)??throw new InvalidDataException();
        var scale=Math.Min(1d,2200d/Math.Max(decoded.Width,decoded.Height));
        int w=Math.Max(1,(int)(decoded.Width*scale)), h=Math.Max(1,(int)(decoded.Height*scale));
        bool swap=(int)codec.EncodedOrigin>=5;
        using var output=new SKBitmap(swap?h:w,swap?w:h);
        using var canvas=new SKCanvas(output); canvas.Clear(SKColors.White);
        canvas.Translate(output.Width/2f,output.Height/2f);
        var origin=(int)codec.EncodedOrigin;
        canvas.RotateDegrees(origin switch { 3 or 4=>180, 5 or 8=>-90, 6 or 7=>90, _=>0 });
        if(origin is 2 or 4 or 5 or 7) canvas.Scale(-1,1);
        using var paint=new SKPaint { FilterQuality=SKFilterQuality.High };
        canvas.DrawBitmap(decoded,new SKRect(-w/2f,-h/2f,w/2f,h/2f),paint);
        using var data=output.Encode(SKEncodedImageFormat.Jpeg,92);
        return "data:image/jpeg;base64,"+Convert.ToBase64String(data.ToArray());
    }
    private static Bitmap Decode(string data)=>new(new MemoryStream(Convert.FromBase64String(data[(data.IndexOf(',')+1)..])));
    private void Attach(string? data)
    {
        attachment=data;thumbnail.IsVisible=data!=null;thumbnail.Child=null;
        if(data!=null)
        {
            var img=new Image { Source=Decode(data),Height=58,Width=76,Stretch=Stretch.UniformToFill };
            var view=Card(img,9,Light);view.ClipToBounds=true;
            thumbnail.Child=Row(6,ButtonOf(view,()=>ShowImage(data),"预览图片"),IconButton("close","移除图片",()=>Attach(null)));
        }
        RefreshControls();
    }
    private void ShowImage(string data)
    {
        var img=new Image {Source=Decode(data),Stretch=Stretch.Uniform,MaxHeight=Bounds.Height*.78,MaxWidth=Bounds.Width*.84};
        ShowOverlay(ButtonOf(img,Dismiss,"关闭预览").Center());
    }
}
