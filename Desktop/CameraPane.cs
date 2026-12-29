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
    private readonly TextBlock device=Label("正在连接摄像头…",16,Palette.CameraInk,FontWeight.Medium);
    private readonly TextBlock status=Label("摄像头",12,Palette.CameraInk,FontWeight.Medium);
    private readonly Border dot=Card(null,4,Palette.CameraStandby);
    private readonly Viewfinder finder=new();
    private Button shutter=null!, cameraAction=null!;
    private readonly CameraIntent cameraIntent=new();
    private StackPanel placeholder=null!;
    private Bitmap? previewBitmap;
    private byte[]? frame;
    private readonly List<string> attachments = [];
    private readonly List<AttachedDoc> attachedDocs = [];
    private string? attachment => attachments.Count > 0 ? attachments[0] : null;
    private bool HasAttachments => attachments.Count > 0 || attachedDocs.Count > 0;
    private CancellationTokenSource? cameraCts;
    private int scheduled;

    private Control CameraPane()
    {
        dot.Width=dot.Height=7;dot.VerticalAlignment=VerticalAlignment.Center;
        var badge=Card(Row(7,dot,status),16,Palette.CameraBackdrop);badge.Padding=new(12,7);
        badge.HorizontalAlignment=HorizontalAlignment.Left; badge.VerticalAlignment=VerticalAlignment.Top;
        badge.Margin=new(16);
        Closed+=(_,_)=> { cameraIntent.Enabled=false; cameraCts?.Cancel(); };
        var lens=Card(Icon("camera",32,Palette.CameraInk,1.5),22,Palette.CameraLens);
        lens.Width=lens.Height=62;lens.Center();
        var retry=ButtonOf(Row(7,Icon("retry",15,Palette.CameraInk),Label("开启摄像头",13,Palette.CameraInk)),StartCamera,"","Retry");
        retry.Background=Palette.CameraButton; retry.Padding=new(14,9);
        placeholder=Col(14,lens,device.Center(),retry.Center());placeholder.VerticalAlignment=VerticalAlignment.Center;
        placeholder.Center();
        shutter=ButtonOf(Card(null,23,Palette.CameraInk),TakePhoto,"拍照","Shutter");
        shutter.Width=shutter.Height=60;shutter.CornerRadius=new(30);shutter.Padding=new(4);
        shutter.HorizontalContentAlignment=HorizontalAlignment.Stretch;shutter.VerticalContentAlignment=VerticalAlignment.Stretch;
        shutter.BorderThickness=new(2);shutter.BorderBrush=Palette.CameraInk;shutter.IsEnabled=false;
        shutter.Background=Brushes.Transparent;shutter.Resources["ButtonBackgroundDisabled"]=Brushes.Transparent;
        var ring=Card(shutter,30,Palette.CameraRing);
        shutter.Resources["ButtonBorderBrushDisabled"]=Palette.CameraOutline;
        var upload=ButtonOf(Icon("photo",21,Palette.CameraInk),Import,"从本地上传");
        cameraAction=IconButton("camera","开启或关闭摄像头",ToggleCamera);
        foreach(var button in new[]{upload,cameraAction})
        { button.Background=Palette.CameraButton; button.Width=button.Height=44;button.CornerRadius=new(22);button.Padding=new(0); }
        var controls=Row(28,upload,ring,cameraAction).Center();controls.VerticalAlignment=VerticalAlignment.Bottom;
        controls.Margin=new(0,0,0,26);
        var panel=Card(new Grid {Children={finder,preview,placeholder,badge,controls}},Space.RadiusXl);
        panel.SizeChanged+=(_,e)=>finder.IsVisible=frame==null && e.NewSize.Width>=290;
        panel.Background=Palette.CameraGradient;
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
        placeholder.IsVisible=true;finder.IsVisible=finder.Bounds.Width>=290;
        dot.Background=Palette.CameraStandby;status.Text="待机";
        cameraAction.Content=Icon("camera",21,Palette.CameraInk);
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
                        {status.Text="取景中";dot.Background=Palette.CameraActive;cameraAction.Content=Icon("off",21,Palette.CameraInk);}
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
        if(frame is { } bytes)
        {
            AddImageAttachment("data:image/jpeg;base64,"+Convert.ToBase64String(bytes));
            RevealChat();input.Focus();
        }
    }
    private async void Import()
    {
        try
        {
            var files=await StorageProvider.OpenFilePickerAsync(new()
            {
                Title="上传图片或文档（可多选）",
                AllowMultiple=true,
                FileTypeFilter=[
                    new Avalonia.Platform.Storage.FilePickerFileType("图片与学习文档")
                    {
                        Patterns=["*.png","*.jpg","*.jpeg","*.webp","*.pdf","*.docx","*.pptx","*.xlsx","*.txt","*.md","*.csv","*.json","*.py","*.cs","*.js","*.ts","*.java","*.cpp","*.c","*.html","*.tex"]
                    },
                    new Avalonia.Platform.Storage.FilePickerFileType("图片") { Patterns=["*.png","*.jpg","*.jpeg","*.webp"] },
                    new Avalonia.Platform.Storage.FilePickerFileType("文档与代码") { Patterns=["*.pdf","*.docx","*.pptx","*.xlsx","*.txt","*.md","*.csv","*.json","*.py","*.cs","*.js","*.ts","*.java","*.cpp"] }
                ]
            });
            if(files.Count==0) return;
            foreach(var file in files)
            {
                var ext=Path.GetExtension(file.Name).ToLowerInvariant();
                if(ext is ".png" or ".jpg" or ".jpeg" or ".webp")
                {
                    await using var stream=await file.OpenReadAsync();
                    AddImageAttachment(await Task.Run(()=>ImageData(stream)));
                }
                else if(Taiye.AI.DocumentReader.IsSupportedExtension(file.Name))
                {
                    var localPath=file.Path.LocalPath;
                    var extracted=await Task.Run(()=>Taiye.AI.DocumentReader.Read(localPath));
                    AddDocAttachment(new AttachedDoc(extracted.FileName,extracted.Kind,extracted.Text));
                }
            }
            RevealChat();input.Focus();
        }
        catch(Exception ex) {Notify(ex is InvalidOperationException?ex.Message:"文件无法读取，请检查格式或大小（图片 ≤ 15 MB，文档 ≤ 25 MB）");}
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
        attachments.Clear();
        if(data!=null) attachments.Add(data);
        else attachedDocs.Clear();
        RebuildAttachmentsStrip();
    }
    private void AttachMany(IReadOnlyList<string>? imgs, IReadOnlyList<AttachedDoc>? docs=null)
    {
        attachments.Clear();
        attachedDocs.Clear();
        if(imgs!=null) attachments.AddRange(imgs.Take(4));
        if(docs!=null) attachedDocs.AddRange(docs.Take(4));
        RebuildAttachmentsStrip();
    }
    private void AddImageAttachment(string data)
    {
        if(attachments.Count>=4) { Notify("单次最多附加 4 张图片"); return; }
        attachments.Add(data);
        RebuildAttachmentsStrip();
    }
    private void AddDocAttachment(AttachedDoc doc)
    {
        if(attachedDocs.Count>=4) { Notify("单次最多附加 4 份文档"); return; }
        attachedDocs.Add(doc);
        RebuildAttachmentsStrip();
    }
    private void RebuildAttachmentsStrip()
    {
        thumbnail.IsVisible=HasAttachments;
        thumbnail.Child=null;
        if(HasAttachments)
        {
            var strip=new WrapPanel { Orientation=Orientation.Horizontal, ItemSpacing=8, LineSpacing=8 };
            for(int i=0;i<attachments.Count;i++)
            {
                int idx=i;
                var data=attachments[i];
                var img=new Image { Source=Decode(data),Height=76,Width=102,Stretch=Stretch.Uniform };
                var view=Card(img,11,Subtle);
                view.ClipToBounds=true; view.BorderThickness=new(1); view.BorderBrush=Line;
                var open=ButtonOf(view,()=>ShowImage(data),"预览图片",idx==0?"PreviewAttachment":$"PreviewAttachment:{idx}");
                open.Padding=new(0);
                var remove=ButtonOf(Icon("close",14,Palette.CameraInk,2.1),()=>{ attachments.RemoveAt(idx); RebuildAttachmentsStrip(); },
                    "移除图片",idx==0?"RemoveAttachment":$"RemoveAttachment:{idx}");
                remove.Width=remove.Height=26;
                remove.Padding=new(0);
                remove.Background=Palette.ThumbnailAction;
                remove.CornerRadius=new(13);
                remove.BorderThickness=new(2); remove.BorderBrush=Palette.CameraInk;
                remove.VerticalAlignment=VerticalAlignment.Top; remove.HorizontalAlignment=HorizontalAlignment.Right;
                remove.Margin=new(0,-6,-6,0);

                var crop=ButtonOf(Icon("crop",13,Palette.CameraInk,2.0),()=>OpenImageCropper(idx),
                    "框选裁剪题目区域",idx==0?"CropAttachment":$"CropAttachment:{idx}");
                crop.Width=crop.Height=24;
                crop.Padding=new(0);
                crop.Background=Palette.ThumbnailAction;
                crop.CornerRadius=new(12);
                crop.BorderThickness=new(1.5); crop.BorderBrush=Palette.CameraInk;
                crop.VerticalAlignment=VerticalAlignment.Bottom; crop.HorizontalAlignment=HorizontalAlignment.Right;
                crop.Margin=new(0,0,4,4);

                strip.Children.Add(new Grid {HorizontalAlignment=HorizontalAlignment.Left,Children={open,crop,remove}});
            }
            for(int i=0;i<attachedDocs.Count;i++)
            {
                int idx=i;
                var doc=attachedDocs[i];
                var delDoc=IconButton("close","移除文档",()=>{ attachedDocs.RemoveAt(idx); RebuildAttachmentsStrip(); },size:13,color:Muted);
                delDoc.Width=delDoc.Height=22;
                var chip=Card(Row(6,Icon("doc",15,Accent),Label($"{doc.Name} · {doc.Kind}",12.5,Ink,FontWeight.Medium),delDoc),10,Subtle);
                chip.BorderBrush=Line; chip.BorderThickness=new(1);
                chip.Padding=new(10,6);
                chip.VerticalAlignment=VerticalAlignment.Center;
                strip.Children.Add(chip);
            }
            thumbnail.Child=strip;
        }
        RefreshControls();
    }
    private void OpenImageCropper(int index)
    {
        if(index<0 || index>=attachments.Count) return;
        var original=attachments[index];
        var bmp=Decode(original);
        var cropper=new ImageCropView(bmp) { Height=Math.Clamp(Bounds.Height*.58,280,460), Width=Math.Clamp(Bounds.Width*.64,420,700) };
        var hint=Label("按住鼠标拖动框选要识别的单道题目区域",13,Muted);
        var resetBtn=ButtonOf(Label("恢复全图",13,Muted),()=>cropper.Reset());
        var cancelBtn=ButtonOf(Label("取消",13.5),Dismiss);
        var applyBtn=Primary("确认裁剪",()=>{
            try
            {
                attachments[index]=ImageCropView.CropDataUrl(original,cropper.NormalizedCrop);
                Dismiss();
                RebuildAttachmentsStrip();
                Notify("已裁剪图片区域");
            }
            catch { Notify("裁剪失败，请重试"); }
        },"ConfirmCrop");
        var top=Cells("*,Auto","Auto",(Label("框选裁题",18,Ink,FontWeight.SemiBold),0,0),(IconButton("close","关闭",Dismiss),1,0));
        var bottom=Cells("*,Auto","Auto",(resetBtn,0,0),(Row(Space.Sm,cancelBtn,applyBtn),1,0));
        var card=Card(Col(Space.Md,top,hint,Card(cropper,12,Palette.Canvas),bottom),20,Surface,"0 15 48 0 #28000000");
        card.Name="CropperModal";
        card.Padding=new(Space.Xl);
        card.VerticalAlignment=VerticalAlignment.Center;
        ShowOverlay(card.Center());
    }
    private void ShowImage(string data)
    {
        var img=new Image {Source=Decode(data),Stretch=Stretch.Uniform,MaxHeight=Bounds.Height*.78,MaxWidth=Bounds.Width*.84};
        ShowOverlay(ButtonOf(img,Dismiss,"关闭预览").Center());
    }
}
