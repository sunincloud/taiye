using System.Text.Json;
using Taiye.AI;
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
    private sealed record Preferences(string Model,bool Persist,bool AutoCamera,bool AutoFold=true,
        Provider Provider=Provider.Compatible,string? Reasoning=null, int? Budget=null,string? RunMode=null,
        bool Dark=false,string? AccentColor=null,bool RememberKey=true,bool CloudTts=false,
        bool WebSearchEnabled=true,WebSearchMode WebSearchMode=WebSearchMode.Auto,
        LocalSearchEngine LocalSearchEngine=LocalSearchEngine.Auto,string? SearxngUrl=null,
        bool WebSearchFetchPages=true,bool AgentToolsEnabled=true,List<McpServerConfig>? McpServers=null,bool McpRequireApproval=true);
    private void BindStorage(string? folder)
    {
        dataFolder=folder;
        if(folder!=null)
        {
            history=new History(folder);
            learningMemory=new LearningMemory(folder);
            credentialStore=new CredentialStore(folder);
            preferencesPath=Path.Combine(folder,"preferences.json");
        }
        else
        {
            history=null;
            learningMemory=null;
            credentialStore=null;
            preferencesPath=null;
        }
    }
    private bool SwitchDataFolder(string targetFolder,bool resetToDefault,out string message)
    {
        try
        {
            bool wasMemoryOnly=dataFolder==null;
            var next=resetToDefault
                ? DataDirectory.ResetToDefault(dataFolder,storageConfigOverride)
                : DataDirectory.Migrate(dataFolder,targetFolder,storageConfigOverride);
            BindStorage(next);
            if(wasMemoryOnly) { persist=true; rememberKey=true; }
            SavePreferences();
            SaveHistory();
            SaveMemory();
            message=resetToDefault?$"已恢复默认数据目录：{next}":$"已迁移并切换数据目录：{next}";
            return true;
        }
        catch(Exception ex)
        {
            message=ex.Message;
            return false;
        }
    }
    private static void OpenFolderInFileManager(string folder)
    {
        try
        {
            if(!Directory.Exists(folder)) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName=folder,
                UseShellExecute=true
            });
        }
        catch { }
    }
    private void LoadLocal(string configDirectory)
    {
        Preferences? loadedPrefs=null;
        try
        {
            if(File.Exists(preferencesPath) && JsonSerializer.Deserialize<Preferences>(File.ReadAllText(preferencesPath)) is { } p)
            {
                loadedPrefs=p;
                persist=p.Persist; autoCamera=p.AutoCamera; autoFold=p.AutoFold; cloudTts=p.CloudTts;
                webSearchEnabled=p.WebSearchEnabled;
                webSearchMode=Enum.IsDefined(p.WebSearchMode) && p.WebSearchMode!=WebSearchMode.Off ? p.WebSearchMode : WebSearchMode.Auto;
                localSearchEngine=Enum.IsDefined(p.LocalSearchEngine) ? p.LocalSearchEngine : LocalSearchEngine.Auto;
                searxngUrl=p.SearxngUrl?.Trim()??"";
                webSearchFetchPages=p.WebSearchFetchPages;
                agentToolsEnabled=p.AgentToolsEnabled;
                mcpRequireApproval=p.McpRequireApproval;
                mcpServers.Clear();
                if(p.McpServers!=null) mcpServers.AddRange(p.McpServers);
                rememberKey=credentialStore!=null && p.RememberKey;
                var accent=Color.TryParse(p.AccentColor,out var color)?color:Appearance.Default.Accent;
                Palette.Apply(new Appearance(p.Dark,Color.FromRgb(accent.R,accent.G,accent.B)));
                if(Enum.IsDefined(p.Provider))
                {
                    service=new(p.Provider,p.Provider==Provider.Compatible?"":p.Provider.Address(),Model:p.Model?.Trim()??"",
                        Choice:new ReasoningSelection(p.Reasoning,p.Budget,p.RunMode));
                }
            }
        }
        catch { Notify("偏好设置无法读取，已使用默认值"); }
        try
        {
            if(rememberKey && credentialStore!=null)
            {
                foreach(var (name,cred) in credentialStore.Load())
                {
                    if(!Enum.TryParse<Provider>(name,out var provider) || string.IsNullOrWhiteSpace(cred.Key)) continue;
                    var addr=provider==Provider.Compatible ? cred.Address.TrimEnd('/') : provider.Address();
                    if(string.IsNullOrWhiteSpace(addr)) continue;
                    var existing=provider==service.Provider ? service : new Connection(provider,addr);
                    var restored=existing with { Address=addr, Key=cred.Key };
                    connections[provider]=restored;
                    if(provider==service.Provider) service=restored;
                }
            }
        }
        catch { /* Ignore unreadable credential blob and start clean. */ }
        try
        {
            if(persist && history!=null) chats.AddRange(history.Load());
            if(persist && learningMemory!=null) memorySnapshot=learningMemory.Load();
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
            if(address.Length>0 && token.Length>0 && !service.Ready)
            {
                presetKey=token;
                service=new(Provider.Compatible,address,token,Model:loadedPrefs?.Provider==Provider.Compatible?loadedPrefs.Model?.Trim()??"":"");
            }
        }
        catch { Notify("无法读取连接预设，请检查配置"); }
    }
    private void SavePreferences()
    {
        if(preferencesPath==null) return;
        try
        {
            File.WriteAllText(preferencesPath,JsonSerializer.Serialize(new Preferences(
                service.Model,
                persist,autoCamera,autoFold,service.Provider,service.Choice?.Level,service.Choice?.Budget,service.Choice?.Mode,
                Palette.Current.Dark,Palette.Current.Accent.ToString(),rememberKey,cloudTts,
                webSearchEnabled,webSearchMode,localSearchEngine,string.IsNullOrWhiteSpace(searxngUrl)?null:searxngUrl,webSearchFetchPages,
                agentToolsEnabled,mcpServers.Count>0?mcpServers:null,mcpRequireApproval)));
        }
        catch { Notify("设置仅本次有效，数据目录不可写"); }
        SaveCredentials();
    }
    private void SaveCredentials()
    {
        if(credentialStore==null) return;
        try
        {
            if(!rememberKey) { credentialStore.Clear(); return; }
            var map=new Dictionary<string,SavedCredential>();
            foreach(var conn in connections.Values.Append(service))
            {
                if(!conn.Ready) continue;
                // Do not duplicate an external preset file key into the credential store.
                if(conn.Provider==Provider.Compatible && conn.Key==presetKey) continue;
                map[conn.Provider.ToString()]=new SavedCredential(conn.Address,conn.Key);
            }
            credentialStore.Save(map);
        }
        catch { /* Credential save failure must not block preferences. */ }
    }
    private void SaveHistory()
    {
        if(!persist || history==null) return;
        try { history.Save(chats); } catch { Notify("历史记录保存失败，请检查磁盘或权限"); }
    }
    private void SaveMemory()
    {
        if(!persist || learningMemory==null) return;
        try { learningMemory.Save(memorySnapshot); } catch { }
    }
    private Action? onDismiss;
    private void ShowOverlay(Control content)
    {
        var back=new Border {Background=Palette.Scrim};
        back.PointerPressed+=(_,e)=>{Dismiss();e.Handled=true;};
        overlay.Child=new Grid {Children={back,content}};overlay.IsVisible=true;
        layers.Children[0].IsHitTestVisible=false;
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
        onDismiss?.Invoke();onDismiss=null;
        overlay.IsVisible=false;overlay.Child=null;layers.Children[0].IsHitTestVisible=true;
        input.Focus();
    }
    private readonly StackPanel entries=Col(3);
    private readonly TextBox filter=new() { Name="Filter",Watermark="搜索对话",CornerRadius=new(10),
        BorderThickness=new(0),Background=Surface,IsVisible=false };
    private void Search()
    {
        filter.IsVisible=!filter.IsVisible;
        if(filter.IsVisible) filter.Focus(); else filter.Text="";
    }
    private Control HistoryPane()
    {
        filter.TextChanged+=(_,_)=>PopulateHistory();
        var create=ButtonOf(Row(9,Icon("new",18,Palette.OnAction),Label("新建对话",14,Palette.OnAction,FontWeight.SemiBold)),
            ()=>Switch(new()),"Ctrl+N","NewChat");
        create.Background=Palette.Action;create.CornerRadius=new(12);create.Height=44;
        create.Classes.Remove("action");
        create.Resources["ButtonBackgroundPointerOver"]=Palette.ActionHover;
        create.Resources["ButtonBackgroundPressed"]=Palette.ActionPressed;
        create.HorizontalAlignment=HorizontalAlignment.Stretch;
        var memoryBtn=ButtonOf(Row(9,Icon("book",18,Muted),Label("学习记忆与错题本",14)),OpenMemoryCenter,"查看错题本与长期学习记忆","MemoryCenter");
        memoryBtn.HorizontalAlignment=HorizontalAlignment.Stretch;
        memoryBtn.HorizontalContentAlignment=HorizontalAlignment.Left;
        memoryBtn.Height=40;
        var settings=ButtonOf(Row(9,Icon("settings",18,Muted),Label("设置",14)),Settings,"设置","Settings");
        settings.HorizontalAlignment=HorizontalAlignment.Stretch;
        settings.HorizontalContentAlignment=HorizontalAlignment.Left;
        settings.Height=40;
        var scroll=new ScrollViewer { Content=entries,Margin=new(0,Space.Md,0,Space.Sm+2),
            HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var bottom=Col(4,new Border {Height=1,Background=Line,Margin=new(0,0,0,4)},memoryBtn,settings);
        var pane=Cells("*","Auto,*,Auto",(Col(Space.Sm+1,create,filter),0,0),(scroll,0,1),(bottom,0,2));
        pane.Margin=new(Space.Lg,Space.Xs,Space.Lg,Space.Lg);return pane;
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
            var caption=Label(group.Key,12,Muted,FontWeight.Medium);caption.Margin=new(10,16,0,6);entries.Children.Add(caption);
            foreach(var chat in group)
            {
                var active=current==chat;
                var text=Label(chat.Title,14,active?Accent:Ink,active?FontWeight.SemiBold:FontWeight.Normal);
                var link=ButtonOf(Cells("Auto,*","Auto",(Icon(chat.Pinned?"pin":"chat",17,active?Accent:Muted),0,0),
                    (text,1,0)),()=>Switch(chat),chat.Title);
                link.HorizontalAlignment=HorizontalAlignment.Stretch;
                link.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                link.Padding=new(10,10,0,10);
                link.MinHeight=44;
                text.Margin=new(9,0,0,0);
                var row=Cells("*,Auto","Auto",(link,0,0));
                var more=IconButton("more","管理对话",()=>ManageChat(chat,row),"ChatMenu:"+chat.Id,size:17,color:Muted);
                more.Width=more.Height=32;more.Margin=new(0,0,Space.Xs,0);more.VerticalAlignment=VerticalAlignment.Center;
                Grid.SetColumn(more,1);
                row.Children.Add(more);
                row.ContextRequested+=(_,e)=>{ManageChat(chat,row);e.Handled=true;};
                entries.Children.Add(Card(row,11,active?Selected:Brushes.Transparent));
            }
        }
        if(entries.Children.Count==0)
        {
            var empty=Label(chats.Count==0?"还没有历史对话":"没有匹配的对话",13,Muted).Center();
            empty.Margin=new(0,25);entries.Children.Add(empty);
        }
    }
    private void ManageChat(Chat chat, Control anchor)
    {
        var menu=Col(2);
        menu.Width=185;
        void Run(Action action)
        {
            activeFlyout?.Hide();
            action();
        }
        menu.Children.Add(MenuRow(chat.Pinned?"取消置顶":"置顶",()=>Run(()=>{
            chat.Pinned=!chat.Pinned;
            SaveHistory();
            PopulateHistory();
        }),"pin",id:"PinChat"));
        menu.Children.Add(MenuRow("重命名",()=>Run(()=>Rename(chat)),"edit",id:"RenameChat"));
        menu.Children.Add(MenuRow("导出 Markdown",()=>Run(()=>ExportChatMarkdown(chat)),"download",id:"ExportChat"));
        menu.Children.Add(new Border {Height=1,Background=Line,Margin=new(7,3)});
        menu.Children.Add(MenuRow("删除",()=>Run(()=>Confirm("删除这段对话？","题目、图片和回答都将从本地移除。",()=>{
            if(current==chat) Switch(new());
            chats.Remove(chat);
            SaveHistory();
            PopulateHistory();
        })),"trash",danger:true,id:"DeleteChat"));
        ShowMenu(anchor,menu,PlacementMode.BottomEdgeAlignedLeft);
    }
    private static Button Primary(string text,Action click,string? id=null)
    {
        var b=ButtonOf(Label(text,14,Palette.OnAction,FontWeight.Medium),click,"",id);b.Background=Palette.Action;b.Padding=new(17,10);
        b.Classes.Remove("action");b.Resources["ButtonBackgroundPointerOver"]=Palette.ActionHover;
        b.Resources["ButtonBackgroundPressed"]=Palette.ActionPressed;return b;
    }
    private void Modal(string title,Control body,Button apply)
    {
        var heading=Cells("*,Auto","Auto",(Label(title,20,Ink,FontWeight.SemiBold),0,0),(IconButton("close","关闭",Dismiss),1,0));
        var buttons=Row(12,ButtonOf(Label("取消"),Dismiss),apply);buttons.HorizontalAlignment=HorizontalAlignment.Right;
        var card=Card(Col(18,heading,body,buttons),22,Surface,"0 12 60 0 #260A101F");
        card.Padding=new(24,19,24,23);card.Width=472;card.VerticalAlignment=VerticalAlignment.Center;
        ShowOverlay(card.Center());
    }
    private void Confirm(string title,string hint,Action ok)
    {
        var button=Primary("确认删除",()=>{Dismiss();ok();});
        button.Background=Palette.DangerAction;
        button.Resources["ButtonBackgroundPointerOver"]=Palette.DangerAction;
        button.Resources["ButtonBackgroundPressed"]=Palette.DangerAction;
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
