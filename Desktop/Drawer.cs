using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Taiye.Storage;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

public sealed partial class MainWindow : Window
{
    private sealed record Preferences(string Model,bool Persist,bool AutoCamera,int Effort=2,bool AutoFold=true,bool SendEffort=true);
    private void LoadLocal(string configDirectory)
    {
        try
        {
            if(File.Exists(preferencesPath) && JsonSerializer.Deserialize<Preferences>(File.ReadAllText(preferencesPath)) is { } p)
            {
                if(!string.IsNullOrWhiteSpace(p.Model)) model=p.Model;
                persist=p.Persist; autoCamera=p.AutoCamera;effort=Math.Clamp(p.Effort,0,3);autoFold=p.AutoFold;sendEffort=p.SendEffort;
            }
        }
        catch { Notify("偏好设置无法读取，已使用默认值"); }
        try
        {
            if(persist && history!=null) chats.AddRange(history.Load());
        }
        catch { Notify("无法读取本地记录，请检查文件权限"); }
        try
        {
            var file=Path.Combine(configDirectory,"文本文件.txt");
            if(!File.Exists(file)) return;
            using var reader=new StreamReader(File.OpenRead(file));
            string address="", token="";
            while(reader.ReadLine() is { } line)
            {
                var pair=line.Split(':',2,StringSplitOptions.TrimEntries);
                if(pair.Length!=2) continue;
                if(pair[0].Equals("api",StringComparison.OrdinalIgnoreCase)) address=pair[1].TrimEnd('/');
                if(pair[0].Equals("key",StringComparison.OrdinalIgnoreCase)) token=pair[1];
            }
            endpoint=address; secret=token;
        }
        catch { Notify("无法读取连接预设，请检查配置"); }
    }
    private void SavePreferences()
    {
        if(preferencesPath==null) return;
        try
        {
            File.WriteAllText(preferencesPath,JsonSerializer.Serialize(new Preferences(model,persist,autoCamera,effort,autoFold,sendEffort)));
        }
        catch { Notify("设置仅本次有效，数据目录不可写"); }
    }
    private void SaveHistory()
    {
        if(!persist || history==null) return;
        try { history.Save(chats); } catch { Notify("历史记录保存失败，请检查磁盘或权限"); }
    }
    private void ShowOverlay(Control content)
    {
        var back=new Border {Background=Brush("#39151B24")};
        back.PointerPressed+=(_,e)=>{Dismiss();e.Handled=true;};
        overlay.Child=new Grid {Children={back,content}};overlay.IsVisible=true;
        layers.Children[0].IsHitTestVisible=false;
        layers.Children[0].Effect=new BlurEffect {Radius=5};
        overlay.Focusable=true;overlay.Focus();
        Avalonia.Input.KeyboardNavigation.SetTabNavigation(overlay,Avalonia.Input.KeyboardNavigationMode.Cycle);
        var slide = new TranslateTransform();content.RenderTransform=slide;
        if(content.HorizontalAlignment==HorizontalAlignment.Left) slide.X=-70;else slide.Y=12;
        slide.Transitions=[new Avalonia.Animation.DoubleTransition
        {
            Property=slide.X<0?TranslateTransform.XProperty:TranslateTransform.YProperty,
            Duration=TimeSpan.FromMilliseconds(185),Easing=new Avalonia.Animation.Easings.CubicEaseOut()
        }];
        slide.X=slide.Y=0;
    }
    private void Dismiss()
    {
        overlay.IsVisible=false;overlay.Child=null;layers.Children[0].IsHitTestVisible=true;
        layers.Children[0].Effect=null;input.Focus();
    }
    private readonly StackPanel entries=Col(3);
    private readonly TextBox filter=new() { Name="Filter",Watermark="搜索对话",CornerRadius=new(10),
        BorderThickness=new(0),Background=Brush("#EDEEF1"),IsVisible=false };
    private void Search()
    {
        filter.IsVisible=!filter.IsVisible;
        if(filter.IsVisible) filter.Focus(); else filter.Text="";
    }
    private Control HistoryPane()
    {
        filter.TextChanged+=(_,_)=>PopulateHistory();
        var create=ButtonOf(Row(8,Icon("addchat",18,Blue),Label("开启新对话",14,Blue,FontWeight.Medium)),
            ()=>Switch(new()),"Ctrl+N","NewChat");
        create.Background=Brush("#E6EEFE");create.CornerRadius=new(20);create.Height=40;
        create.HorizontalAlignment=HorizontalAlignment.Stretch;
        var settings=ButtonOf(Row(9,Icon("settings",18,Muted),Label("设置",14)),Settings,"设置","Settings");
        var scroll=new ScrollViewer { Content=entries,Margin=new(0,16,0,8) };
        var bottom=Col(8,new Border {Height=1,Background=Line},settings,new Border {Height=26,Name="ProfileSlot"});
        var pane=Cells("*","Auto,*,Auto",(Col(9,create,filter),0,0),(scroll,0,1),(bottom,0,2));
        pane.Margin=new(12,6,12,10);return pane;
    }
    private static string GroupName(Chat chat)
    {
        if(chat.Pinned) return "置顶";
        return (DateTime.Today-chat.Updated.ToLocalTime().Date).Days switch
        {
            <=0=>"今天",1=>"昨天",<7=>"近七天",_=>"更早"
        };
    }
    private void PopulateHistory()
    {
        entries.Children.Clear();
        var groups=chats.Where(c=>c.Title.Contains(filter.Text?.Trim()??"",StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c=>c.Pinned).ThenByDescending(c=>c.Updated).GroupBy(GroupName);
        foreach(var group in groups)
        {
            var caption=Label(group.Key,12,Muted);caption.Margin=new(10,10,0,5);entries.Children.Add(caption);
            foreach(var chat in group)
            {
                var text=Label(chat.Title,14);
                var b=ButtonOf(text,()=>Switch(chat),"右键管理对话");
                b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                b.Padding=new(10,9);if(current==chat) b.Background=Brush("#E7EAF0");
                var menu=new ContextMenu();
                void Add(string title,Action action)
                {
                    var item=new MenuItem {Header=title};item.Click+=(_,_)=>action();menu.Items.Add(item);
                }
                Add(chat.Pinned?"取消置顶":"置顶",()=>{chat.Pinned=!chat.Pinned;SaveHistory();PopulateHistory();});
                Add("重命名",()=>Rename(chat));
                Add("删除",()=>Confirm("删除这段对话？","题目、图片和回答都将从本地移除。",()=>
                {
                    if(current==chat) Switch(new());
                    chats.Remove(chat);SaveHistory();PopulateHistory();
                }));
                b.ContextMenu=menu;entries.Children.Add(b);
            }
        }
        if(entries.Children.Count==0)
        {
            var empty=Label(chats.Count==0?"还没有历史对话":"没有匹配的对话",13,Muted).Center();
            empty.Margin=new(0,25);entries.Children.Add(empty);
        }
    }
    private static Button Primary(string text,Action click,string? id=null)
    {
        var b=ButtonOf(Label(text,14,White,FontWeight.Medium),click,"",id);b.Background=Ink;b.Padding=new(17,10);
        b.Classes.Remove("action");b.Resources["ButtonBackgroundPointerOver"]=Brush("#42464D");
        b.Resources["ButtonBackgroundPressed"]=Brush("#60646D");return b;
    }
    private void Modal(string title,Control body,Button apply)
    {
        var heading=Cells("*,Auto","Auto",(Label(title,20,Ink,FontWeight.SemiBold),0,0),(IconButton("close","关闭",Dismiss),1,0));
        var buttons=Row(12,ButtonOf(Label("取消"),Dismiss),apply);buttons.HorizontalAlignment=HorizontalAlignment.Right;
        var card=Card(Col(18,heading,body,buttons),22,White,"0 12 60 0 #260A101F");
        card.Padding=new(24,19,24,23);card.Width=472;card.VerticalAlignment=VerticalAlignment.Center;
        ShowOverlay(card.Center());
    }
    private void Confirm(string title,string hint,Action ok)
    {
        var button=Primary("确认删除",()=>{Dismiss();ok();});button.Background=Brush("#D93939");
        Modal(title,Label(hint,14,Muted),button);
    }
    private void Rename(Chat chat)
    {
        var field=new TextBox {Text=chat.Title,MaxLength=64,CornerRadius=new(9)};
        Modal("重命名对话",field,Primary("保存",()=>
        {
            if(string.IsNullOrWhiteSpace(field.Text)) return;chat.Title=field.Text.Trim();
            if(current==chat) titleText.Text=chat.Title;SaveHistory();Dismiss();PopulateHistory();
        }));
        field.Focus();field.SelectAll();
    }
}
