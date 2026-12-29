using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

public sealed partial class MainWindow
{
    private static Button MenuRow(string title, Action action, string? icon=null, bool selected=false,
        bool danger=false, string? id=null)
    {
        var color = danger ? Palette.Danger : selected ? Accent : Ink;
        var text = Label(title,14,color,selected?FontWeight.Medium:FontWeight.Normal);
        var row = Cells("*,Auto","Auto",(text,0,0));
        if(icon!=null)
        {
            row.ColumnDefinitions=new ColumnDefinitions("Auto,*,Auto");
            Grid.SetColumn(text,1);
            text.Margin=new(11,0,0,0);
            row.Children.Add(Icon(icon,18,danger||selected?color:Muted));
        }
        if(selected)
        {
            var check=Icon("check",17,Accent);
            check.Margin=new(10,0,0,0);
            Grid.SetColumn(check,row.ColumnDefinitions.Count-1);
            row.Children.Add(check);
        }
        var button=ButtonOf(row,action,title.Length>25?title:"",id);
        button.MinHeight=42;
        button.Padding=new(12,8);
        button.HorizontalAlignment=HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        if(selected) button.Background=Selected;
        if(danger)
        {
            button.Classes.Remove("action");
            button.Resources["ButtonBackgroundPointerOver"]=Palette.DangerFill;
            button.Resources["ButtonBackgroundPressed"]=Palette.DangerFill;
        }
        return button;
    }

    private Flyout ShowMenu(Control anchor, Control body, PlacementMode placement, double padding=7)
    {
        var previous=activeFlyout;
        activeFlyout=null;
        if(previous?.Content is Visual prevVisual) StopTrackEffects(prevVisual);
        previous?.Hide();
        var card=Card(body,16,Surface,"0 5 16 0 #220A151D, 0 1 3 0 #100A151D");
        card.BorderBrush=Line;
        card.BorderThickness=new(1);
        card.Padding=new(padding);
        card.Margin=new(14);
        var above=placement==PlacementMode.TopEdgeAlignedRight || placement==PlacementMode.TopEdgeAlignedLeft;
        var transform=new TranslateTransform(0,above?5:-5);
        card.RenderTransform=transform;
        card.Opacity=0;
        card.Transitions=[new DoubleTransition {Property=OpacityProperty,Duration=TimeSpan.FromMilliseconds(110)}];
        transform.Transitions=[new DoubleTransition {Property=TranslateTransform.YProperty,
            Easing=new CubicEaseOut(),Duration=TimeSpan.FromMilliseconds(150)}];
        var flyout=new Flyout
        {
            Placement=placement, VerticalOffset=above?8:-8,
            Content=card, ShowMode=FlyoutShowMode.Standard
        };
        bool closing=false;
        flyout.Opened+=(_,_)=>{card.Opacity=1;transform.Y=0;};
        flyout.Closing+=(_,e)=>
        {
            if(closing || activeFlyout!=flyout) return;
            e.Cancel=true;
            closing=true;
            StopTrackEffects(card);
            card.IsHitTestVisible=false;
            card.Opacity=0;
            transform.Y=above?4:-4;
            Avalonia.Threading.DispatcherTimer.RunOnce(()=>flyout.Hide(),TimeSpan.FromMilliseconds(105));
        };
        flyout.Closed+=(_,_)=>{StopTrackEffects(card);if(activeFlyout==flyout) activeFlyout=null;};
        activeFlyout=flyout;
        flyout.ShowAt(anchor);
        return flyout;
    }

    private static void StopTrackEffects(Visual root)
    {
        foreach(var track in root.GetVisualDescendants().OfType<EffortTrack>())
            track.StopEffects();
    }

    private static readonly string[] modeIcons=["steps","hint","answer","edit"];

    private void ChooseMode()
    {
        var panel=Col(2);
        panel.Width=184;
        foreach(var (label,index) in modes.Select((label,index)=>(label,index)))
        {
            panel.Children.Add(MenuRow(label,()=>{
                activeFlyout?.Hide();
                mode=index;
                RefreshControls();
            },modeIcons[index],index==mode,id:"AnswerMode"+index));
        }
        ShowMenu(modeButton,panel,PlacementMode.TopEdgeAlignedLeft);
    }

    private void OpenComposerTools()
    {
        var panel=Col(2);
        panel.Width=222;
        panel.Children.Add(MenuRow("上传图片或文档",()=>{
            activeFlyout?.Hide();
            Import();
        },"clip",id:"Import"));
        panel.Children.Add(MenuRow("强制联网搜索",()=>{
            activeFlyout?.Hide();
            forceWebSearch=!forceWebSearch;
            RefreshControls();
            Notify(forceWebSearch?"本次已开启强制联网搜索":"已恢复默认 AI 自主联网");
        },"globe",forceWebSearch,id:"ForceWebSearch"));
        panel.Children.Add(new Border {Height=1,Background=Line,Margin=new(7,3)});
        panel.Children.Add(MenuRow("学习记忆与错题本",()=>{
            activeFlyout?.Hide();
            OpenMemoryCenter();
        },"book",id:"OpenMemory"));
        panel.Children.Add(MenuRow("工具与 MCP 设置…",()=>{
            activeFlyout?.Hide();
            SettingsTab("McpTab");
        },"plug",id:"OpenMcpSettings"));
        panel.Children.Add(MenuRow("联网搜索设置…",()=>{
            activeFlyout?.Hide();
            SettingsTab("WebSearchTab");
        },"settings",id:"OpenWebSearchSettings"));
        ShowMenu(toolsButton,panel,PlacementMode.TopEdgeAlignedLeft);
    }

    private (int Tokens, int Images, int Percent) EstimateCurrentSessionContext()
    {
        var wire=new List<Taiye.AI.Turn>();
        foreach(var m in current.Messages) wire.Add(ToWireTurn(m));
        int tokens=Taiye.AI.ContextManager.EstimateTotalTokens(wire);
        int imgs=current.Messages.Sum(m=>m.AllImages().Count);
        int pct=Math.Clamp((int)Math.Round(tokens*100.0/Taiye.AI.ContextManager.DefaultBudgetTokens),0,100);
        return (tokens,imgs,pct);
    }

    private void RefreshContextMeter(string? activePhase=null)
    {
        if(contextMeterButton==null) return;
        if(!string.IsNullOrWhiteSpace(activePhase))
        {
            contextMeterButton.Background=Selected;
            contextMeterButton.Content=Row(5,Icon("spark",12.5,Accent),Label(activePhase,12,Accent,FontWeight.Medium));
            return;
        }
        var (tokens,_,pct)=EstimateCurrentSessionContext();
        if(current.Messages.Count==0)
        {
            int mcpCount=mcpServers.Count(s=>s.Enabled);
            string tag=agentToolsEnabled?(mcpCount>0?$"Agent · {mcpCount} MCP":"Agent 就绪"):"标准对话";
            contextMeterButton.Background=Subtle;
            contextMeterButton.Content=Row(5,Icon("plug",12.5,agentToolsEnabled?Accent:Muted),Label(tag,12,Muted,FontWeight.Medium));
            return;
        }
        string kText=tokens>=1000?$"{tokens/1000.0:0.1}k":tokens.ToString();
        var barColor=pct>=75?Palette.Warning:Accent;
        var track=new Border { Width=34, Height=4, CornerRadius=new(2), Background=Line, ClipToBounds=true, VerticalAlignment=VerticalAlignment.Center };
        track.Child=new Border { Width=Math.Max(2,34.0*pct/100.0), Height=4, CornerRadius=new(2), Background=barColor, HorizontalAlignment=HorizontalAlignment.Left };
        contextMeterButton.Background=Subtle;
        contextMeterButton.Content=Row(6,track,Label($"{kText} ({pct}%)",11.5,pct>=75?Palette.Warning:Muted,FontWeight.Medium));
    }

    private void ShowContextPopover()
    {
        var (tokens,imgs,pct)=EstimateCurrentSessionContext();
        int mcpCount=mcpServers.Count(s=>s.Enabled);
        var panel=Col(Space.Sm);
        panel.Width=264;

        var title=Row(6,Icon("plug",14,Accent),Label("Agent 会话状态",13.5,Ink,FontWeight.SemiBold));
        var barTrack=new Border { Height=6, CornerRadius=new(3), Background=Line, ClipToBounds=true };
        barTrack.Child=new Border
        {
            Width=Math.Max(4,240.0*pct/100.0), Height=6, CornerRadius=new(3),
            Background=pct>=75?Palette.Warning:Accent, HorizontalAlignment=HorizontalAlignment.Left
        };
        var usageLine=Label($"上下文估算：{tokens:N0} / {Taiye.AI.ContextManager.DefaultBudgetTokens:N0} tokens（{pct}%）",12,Muted);
        var metaLine=Label($"消息：{current.Messages.Count} 条 · 图片：{imgs} 张 · 工具：{(agentToolsEnabled?$"7 内置 + {mcpCount} MCP":"已关闭")}",12,Muted);
        metaLine.TextWrapping=TextWrapping.Wrap;

        var compactBtn=ButtonOf(Row(6,Icon("collapse",14,Accent),Label("立即压缩上下文 (/compact)",12.5,Accent,FontWeight.Medium)),()=>{
            activeFlyout?.Hide();
            CompactCurrentChat();
        },"压缩早期历史并清理远期大图占用","CompactContextButton");
        compactBtn.Background=Selected;
        compactBtn.HorizontalAlignment=HorizontalAlignment.Stretch;
        compactBtn.Height=34;
        compactBtn.IsEnabled=request==null && current.Messages.Count>4;

        var cfgBtn=ButtonOf(Row(6,Icon("settings",14,Muted),Label("工具与 MCP 设置…",12.5,Ink)),()=>{
            activeFlyout?.Hide();
            SettingsTab("McpTab");
        });
        cfgBtn.HorizontalAlignment=HorizontalAlignment.Stretch;
        cfgBtn.Height=34;

        panel.Children.Add(title);
        panel.Children.Add(barTrack);
        panel.Children.Add(usageLine);
        panel.Children.Add(metaLine);
        panel.Children.Add(new Border { Height=1, Background=Line, Margin=new(0,2) });
        panel.Children.Add(compactBtn);
        panel.Children.Add(cfgBtn);
        ShowMenu(contextMeterButton,panel,PlacementMode.BottomEdgeAlignedRight,12);
    }

    private void CompactCurrentChat()
    {
        if(request!=null || current.Messages.Count<=4) { Notify("当前对话较短，无需压缩"); return; }
        int before=EstimateCurrentSessionContext().Tokens;
        int keepRecent=4;
        int cut=current.Messages.Count-keepRecent;
        var summary=new System.Text.StringBuilder("【已压缩早期对话摘要】\n");
        for(int i=0;i<cut;i++)
        {
            var m=current.Messages[i];
            var line=m.Text.ReplaceLineEndings(" ").Trim();
            if(line.Length>120) line=line[..120]+"…";
            summary.AppendLine($"- {(m.Role=="user"?"学生":"助手")}：{line}");
        }
        var kept=current.Messages.Skip(cut).ToList();
        current.Messages.Clear();
        current.Messages.Add(new Taiye.Storage.Entry("assistant",summary.ToString().TrimEnd()));
        current.Messages.AddRange(kept);
        SaveHistory();
        Switch(current);
        int after=EstimateCurrentSessionContext().Tokens;
        Notify($"上下文已压缩（约 {before:N0} → {after:N0} tokens）");
    }
}
