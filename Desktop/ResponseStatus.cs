using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Taiye.AI;
using Taiye.Storage;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

// The indicator belongs to a single request, never to the conversation transcript.
// Renders a unified, chronologically interleaved Thought + Tool Call timeline while streaming,
// matching modern Agent UX (Claude / DeepSeek / ChatGPT / Cursor).
internal sealed class ResponseStatus : IDisposable
{
    private readonly Stopwatch clock=Stopwatch.StartNew();
    private readonly DispatcherTimer timer=new() {Interval=TimeSpan.FromMilliseconds(33)};
    private readonly Image avatar=AppArt.Picture("FrogImageSlot",AppArt.Waiting(0),42);
    private bool writing;
    private string? customStatus;
    private static readonly IBrush Gold=Palette.Warning;
    private readonly LinearGradientBrush captionShimmer=CreateShimmerBrush();
    private readonly LinearGradientBrush reasoningShimmer=CreateShimmerBrush();
    private readonly TextBlock caption=Label("奶蛙深度思考中...",14,Gold,FontWeight.SemiBold);
    private readonly Border[] dots=new Border[3];
    private readonly StackPanel root;

    // Live interleaved timeline (Thought 1 -> Tool 1 -> Thought 2 -> Tool 2 -> ...)
    private readonly StackPanel liveTimeline=Col(Space.Sm);
    private readonly ScrollViewer liveTimelineScroll;
    private readonly Border liveTimelineCard;
    private readonly TextBlock liveTimelineLabel=Label("正在思考...",13,Muted,FontWeight.Medium);
    private readonly Viewbox liveTimelineChevron=Icon("down",13,Muted);
    private readonly StackPanel liveTimelineSection;
    private bool liveTimelineExpanded=true;
    private StringBuilder? activeThoughtBuf;
    private SelectableTextBlock? activeThoughtBlock;
    private int completedToolCount;
    private bool hasTimelineContent;
    private int phase;
    public Control View=>root;

    private static LinearGradientBrush CreateShimmerBrush() => new()
    {
        StartPoint=new RelativePoint(0,0.5,RelativeUnit.Relative),
        EndPoint=new RelativePoint(1,0.5,RelativeUnit.Relative),
        GradientStops=
        {
            new GradientStop { Offset=0 },
            new GradientStop { Offset=0 },
            new GradientStop { Offset=0.15 },
            new GradientStop { Offset=0.3 },
            new GradientStop { Offset=1 }
        }
    };

    private static void UpdateShimmer(LinearGradientBrush brush,Color baseColor,Color highlightColor,double sweep)
    {
        double band=0.26;
        double left=Math.Clamp(sweep-band,0,1);
        double mid=Math.Clamp(sweep,0,1);
        double right=Math.Clamp(sweep+band,0,1);
        brush.GradientStops[0].Color=baseColor;
        brush.GradientStops[0].Offset=0;
        brush.GradientStops[1].Color=baseColor;
        brush.GradientStops[1].Offset=left;
        brush.GradientStops[2].Color=highlightColor;
        brush.GradientStops[2].Offset=mid;
        brush.GradientStops[3].Color=baseColor;
        brush.GradientStops[3].Offset=right;
        brush.GradientStops[4].Color=baseColor;
        brush.GradientStops[4].Offset=1;
    }

    public ResponseStatus()
    {
        caption.Foreground=captionShimmer;
        var avatarSlot=new Border {CornerRadius=new(Space.RadiusMd),ClipToBounds=true,Child=avatar};
        var pulse=Row(4);
        for(int i=0;i<dots.Length;i++)
        {
            dots[i]=Card(null,2,Palette.Warning);
            dots[i].Width=dots[i].Height=4;pulse.Children.Add(dots[i]);
        }
        var row=Row(Space.Sm+1,avatarSlot,caption,pulse);row.Name="FrogStatus";

        liveTimelineScroll=new ScrollViewer
        {
            Content=liveTimeline, MaxHeight=260,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto
        };
        liveTimelineCard=Card(liveTimelineScroll,Space.RadiusMd,Subtle);
        liveTimelineCard.Padding=new(Space.Md+2,Space.Sm+4);
        liveTimelineCard.BorderBrush=Line;
        liveTimelineCard.BorderThickness=new(1);
        liveTimelineChevron.Margin=new(0,1,0,0);
        liveTimelineLabel.Foreground=reasoningShimmer;
        void SyncLiveChevron()=>liveTimelineChevron.RenderTransform=new RotateTransform(liveTimelineExpanded?180:0);
        SyncLiveChevron();
        var toggle=ButtonOf(Row(6,Icon("spark",14,Accent),liveTimelineLabel,liveTimelineChevron),()=>
        {
            liveTimelineExpanded=!liveTimelineExpanded;
            liveTimelineCard.IsVisible=liveTimelineExpanded;
            SyncLiveChevron();
        },"展开或收起思考与工具执行过程","ToggleLiveReasoning");
        toggle.Padding=new(Space.Sm,5);
        toggle.HorizontalAlignment=HorizontalAlignment.Left;
        liveTimelineSection=Col(6,toggle,liveTimelineCard);
        liveTimelineSection.Name="LiveReasoningPanel";
        liveTimelineSection.IsVisible=false;

        root=Col(Space.Sm,row,liveTimelineSection);
        ApplyShimmerFrame(0);
        timer.Tick+=Tick;timer.Start();
    }

    public void SetSearching(string statusText)
    {
        customStatus=statusText;
        caption.Text=statusText;
        caption.Opacity=1;
        caption.Foreground=captionShimmer;
    }

    public void EndSearching()
    {
        if(customStatus==null) return;
        customStatus=null;
        caption.Text=phase==0?"奶蛙深度思考中...":"奶蛙智慧";
    }

    private void RevealTimeline()
    {
        hasTimelineContent=true;
        if(!liveTimelineSection.IsVisible)
            liveTimelineSection.IsVisible=true;
        if(liveTimelineExpanded)
            Dispatcher.UIThread.Post(liveTimelineScroll.ScrollToEnd,DispatcherPriority.Loaded);
    }

    public void AppendReasoning(string chunk)
    {
        if(string.IsNullOrEmpty(chunk)) return;
        if(activeThoughtBuf==null || activeThoughtBlock==null)
        {
            activeThoughtBuf=new StringBuilder();
            activeThoughtBlock=new SelectableTextBlock
            {
                Foreground=Muted, TextWrapping=TextWrapping.Wrap, FontSize=13.5, LineHeight=22
            };
            var rail=new Border
            {
                Width=2, CornerRadius=new(1), Background=Palette.Accent, Opacity=0.45,
                Margin=new(5,3,Space.Md-2,3), VerticalAlignment=VerticalAlignment.Stretch
            };
            var thoughtRow=Cells("Auto,*","Auto",(rail,0,0),(activeThoughtBlock,1,0));
            liveTimeline.Children.Add(thoughtRow);
        }
        activeThoughtBuf.Append(chunk);
        activeThoughtBlock.Text=activeThoughtBuf.ToString().TrimStart();
        if(!writing)
        {
            liveTimelineLabel.Text=completedToolCount>0
                ? $"继续思考中 · 已调用 {completedToolCount} 步工具..."
                : "正在思考...";
        }
        RevealTimeline();
    }

    public void UpdateStep(AgentStepInfo step)
    {
        // Close any active thought segment so post-tool reflection starts a fresh chronological Thought node below this tool!
        activeThoughtBuf=null;
        activeThoughtBlock=null;

        string toolIcon=ToolIconKey(step.Tool);
        string durationText=FormatDuration(step.ElapsedMs);
        string desc=string.IsNullOrWhiteSpace(step.Input)
            ? step.Summary
            : (step.InProgress ? step.Summary : $"{step.Input}  →  {step.Summary}");

        Control BuildLiveToolContent(bool runningState)
        {
            var statusIcon=runningState
                ? Icon("spark",14,Accent)
                : Icon(step.Succeeded?"check":"close",14,step.Succeeded?Accent:Palette.Danger);
            var titleRow=Row(7,
                Icon(toolIcon,14,runningState?Accent:Muted),
                Label(step.Label,13,Ink,FontWeight.SemiBold),
                statusIcon);
            if(!runningState && durationText.Length>0)
                titleRow.Children.Add(Label(durationText,11.5,Muted));
            var descLabel=Label(desc,12.5,Muted);
            descLabel.TextWrapping=TextWrapping.Wrap;
            return Col(3,titleRow,descLabel);
        }

        if(step.InProgress)
        {
            SetSearching($"正在调用 {step.Label}...");
            liveTimelineLabel.Text=$"正在调用 {step.Label}...";
            for(int i=liveTimeline.Children.Count-1;i>=0;i--)
            {
                if(liveTimeline.Children[i] is Border existing && Equals(existing.Tag,step.Tool))
                {
                    existing.Child=BuildLiveToolContent(runningState:true);
                    RevealTimeline();
                    return;
                }
            }
            var card=Card(BuildLiveToolContent(runningState:true),10,Surface);
            card.BorderBrush=Palette.Focus; card.BorderThickness=new(1);
            card.Padding=new(12,8);
            card.Tag=step.Tool;
            liveTimeline.Children.Add(card);
        }
        else
        {
            completedToolCount++;
            EndSearching();
            liveTimelineLabel.Text=$"已完成 {completedToolCount} 步工具调用 · 整理中...";
            for(int i=liveTimeline.Children.Count-1;i>=0;i--)
            {
                if(liveTimeline.Children[i] is Border existing && Equals(existing.Tag,step.Tool))
                {
                    existing.Tag=null;
                    existing.BorderBrush=Line;
                    existing.Child=BuildLiveToolContent(runningState:false);
                    RevealTimeline();
                    return;
                }
            }
            var done=Card(BuildLiveToolContent(runningState:false),10,Surface);
            done.BorderBrush=Line; done.BorderThickness=new(1);
            done.Padding=new(12,8);
            liveTimeline.Children.Add(done);
        }
        RevealTimeline();
    }

    public void BeginWriting(bool collapseReasoning=false)
    {
        if(writing) return;
        writing=true;
        EndSearching();
        avatar.Source=AppArt.Writing;
        caption.Foreground=Gold;
        liveTimelineLabel.Foreground=Muted;
        if(hasTimelineContent)
        {
            liveTimelineLabel.Text=completedToolCount>0 ? $"思考与工具调用 · {completedToolCount} 步" : "思考过程";
            if(collapseReasoning && completedToolCount==0 && liveTimelineExpanded)
            {
                liveTimelineExpanded=false;
                liveTimelineCard.IsVisible=false;
                liveTimelineChevron.RenderTransform=new RotateTransform(0);
            }
        }
    }

    private void ApplyShimmerFrame(double seconds)
    {
        double sweep=(seconds%1.65)/1.65*1.60-0.30;
        var goldBase=Palette.Warning.Color;
        var goldHighlight=Palette.Current.Dark
            ? Palette.Mix(goldBase,Colors.White,.78)
            : Palette.Mix(goldBase,Color.Parse("#FFF4CC"),.82);
        UpdateShimmer(captionShimmer,goldBase,goldHighlight,sweep);

        var mutedBase=Palette.Muted.Color;
        var reasonHighlight=Palette.Current.Dark
            ? Colors.White
            : Palette.Mix(Palette.Accent.Color,Colors.White,.55);
        UpdateShimmer(reasoningShimmer,mutedBase,reasonHighlight,sweep);
    }

    private void Tick(object? sender,EventArgs args)
    {
        double seconds=clock.Elapsed.TotalSeconds;
        if(!writing)
        {
            avatar.Source=AppArt.Waiting(clock.ElapsedMilliseconds);
            ApplyShimmerFrame(seconds);
        }
        if(customStatus!=null)
        {
            caption.Text=customStatus;
            caption.Opacity=1;
            for(int i=0;i<dots.Length;i++)
                dots[i].Opacity=.56+.44*Math.Sin(seconds*5-i*1.4);
            return;
        }
        int next=(int)(seconds/3)%2;
        if(phase!=next)
        {
            phase=next;
            caption.Text=phase==0?"奶蛙深度思考中...":"奶蛙智慧";
        }
        var t=seconds%3;
        caption.Opacity=.18+.82*Math.Min(1,Math.Min(t,3-t)/.21);
        for(int i=0;i<dots.Length;i++)
            dots[i].Opacity=.56+.44*Math.Sin(seconds*5-i*1.4);
    }

    public Control Finish(string model,string level,bool autoFold)
    {
        Dispose();
        var info=Label($"{model}   ·   {level}",13,Muted);
        var detail=Card(info,Space.Sm,Subtle);
        detail.Name="RunInfo";detail.Padding=new(Space.Md,Space.Sm);detail.IsVisible=!autoFold;
        var icon=Icon("down",14,Muted);
        icon.Margin=new(0,1,0,0);
        void Update()=>icon.RenderTransform=new RotateTransform(detail.IsVisible?180:0);
        Update();
        var title=Label($"奶蛙智慧 · 用时 {(int)clock.Elapsed.TotalSeconds} 秒",13,Gold,FontWeight.Medium);
        var portrait=new Border {CornerRadius=new(Space.RadiusSm),ClipToBounds=true,Child=AppArt.Picture("FrogDone",AppArt.Done,34)};
        var button=ButtonOf(Row(Space.Sm,portrait,title,icon),()=>{detail.IsVisible=!detail.IsVisible;Update();},"查看本次请求信息","RunDetails");
        button.Padding=new(2,4);
        button.HorizontalAlignment=HorizontalAlignment.Left;
        return Col(Space.Xs,button,detail);
    }

    // Unified chronologically interleaved timeline card (Thought 1 -> Tool 1 -> Thought 2 -> Tool 2 -> ...).
    public static Control TimelineCard(IReadOnlyList<TraceNode> trace,bool startExpanded)
    {
        int toolCount=trace.Count(n=>n.Kind=="tool");
        bool hasThought=trace.Any(n=>n.Kind=="thought" && !string.IsNullOrWhiteSpace(n.Text));
        var rows=Col(Space.Sm);

        foreach(var node in trace)
        {
            if(node.Kind=="thought")
            {
                var trimmed=node.Text.Trim();
                if(trimmed.Length==0) continue;
                var blocks=Col(Space.Xs+2);
                foreach(var block in RichText.Blocks(trimmed))
                {
                    if(block is SelectableTextBlock tb)
                    {
                        tb.Foreground=Muted;
                        tb.FontSize=13.5;
                        if(!double.IsNaN(tb.LineHeight)) tb.LineHeight=22;
                    }
                    blocks.Children.Add(block);
                }
                var rail=new Border
                {
                    Width=2.5, CornerRadius=new(2), Background=Palette.Accent, Opacity=0.5,
                    Margin=new(5,3,Space.Md,3), VerticalAlignment=VerticalAlignment.Stretch
                };
                rows.Children.Add(Cells("Auto,*","Auto",(rail,0,0),(blocks,1,0)));
            }
            else if(node.Kind=="tool")
            {
                var toolIcon=Icon(ToolIconKey(node.Tool??""),14,Accent);
                var statusIcon=Icon(node.Succeeded?"check":"close",13.5,node.Succeeded?Accent:Palette.Danger);
                var header=Row(7,toolIcon,Label(node.Label??node.Tool??"工具",13,Ink,FontWeight.SemiBold),statusIcon);
                var dur=FormatDuration(node.ElapsedMs);
                if(dur.Length>0) header.Children.Add(Label(dur,11.5,Muted));
                var summary=Label(node.Text,12.5,Muted);
                summary.TextWrapping=TextWrapping.Wrap;
                var col=Col(3,header,summary);
                if(!string.IsNullOrWhiteSpace(node.Input))
                {
                    var inputLine=Label($"参数：{node.Input}",12,Muted);
                    inputLine.TextWrapping=TextWrapping.Wrap;
                    col.Children.Add(inputLine);
                }
                if(!string.IsNullOrWhiteSpace(node.Detail))
                {
                    var detailText=new SelectableTextBlock
                    {
                        Text=node.Detail, FontSize=12, LineHeight=18, Foreground=Muted,
                        TextWrapping=TextWrapping.Wrap, Margin=new(0,4,0,0), IsVisible=false
                    };
                    var hint=Label("点击查看原始返回",11.5,Accent);
                    col.Children.Add(hint);
                    col.Children.Add(detailText);
                    var btn=ButtonOf(col,()=>{
                        detailText.IsVisible=!detailText.IsVisible;
                        hint.Text=detailText.IsVisible?"收起原始返回":"点击查看原始返回";
                    },"展开或收起工具返回详情");
                    btn.HorizontalAlignment=HorizontalAlignment.Stretch;
                    btn.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    btn.Background=Surface;
                    btn.BorderBrush=Line; btn.BorderThickness=new(1);
                    btn.CornerRadius=new(10);
                    btn.Padding=new(12,8);
                    rows.Children.Add(btn);
                }
                else
                {
                    var card=Card(col,10,Surface);
                    card.BorderBrush=Line; card.BorderThickness=new(1);
                    card.Padding=new(12,8);
                    rows.Children.Add(card);
                }
            }
        }

        var body=Card(rows,Space.RadiusMd,Subtle);
        body.Name="ReasoningBody";
        body.Padding=new(Space.Md,Space.Sm+4);
        body.BorderBrush=Line;
        body.BorderThickness=new(1);
        body.IsVisible=startExpanded;

        var chevron=Icon("down",13,Muted);
        chevron.Margin=new(0,1,0,0);
        void Sync()=>chevron.RenderTransform=new RotateTransform(body.IsVisible?180:0);
        Sync();
        string titleLabel=toolCount>0
            ? (hasThought ? $"思考与工具调用 · {toolCount} 步" : $"工具调用 · {toolCount} 步")
            : "思考过程";
        var toggle=ButtonOf(Row(6,Icon(toolCount>0?"plug":"spark",14,Accent),Label(titleLabel,13,toolCount>0?Ink:Muted,FontWeight.Medium),chevron),()=>
        {
            body.IsVisible=!body.IsVisible;
            Sync();
        },"展开或收起思考与工具调用过程","ReasoningToggle");
        toggle.Padding=new(Space.Sm,5);
        toggle.Margin=new(-Space.Sm,0,0,0);
        toggle.HorizontalAlignment=HorizontalAlignment.Left;
        return Col(6,toggle,body);
    }

    public static Control ReasoningCard(string reasoning,bool startExpanded) =>
        TimelineCard([new TraceNode("thought",reasoning)],startExpanded);

    public static Control SourcesCard(IReadOnlyList<SearchSource> sources,bool startExpanded)
    {
        var items=Col(Space.Xs+2);
        for(int i=0;i<sources.Count;i++)
        {
            var src=sources[i];
            var indexBadge=Card(Label((i+1).ToString(),11.5,Accent,FontWeight.SemiBold).Center(),6,Selected);
            indexBadge.Width=22; indexBadge.Height=22;
            indexBadge.VerticalAlignment=VerticalAlignment.Top;
            indexBadge.Margin=new(0,1,Space.Sm,0);

            string host=Uri.TryCreate(src.Url,UriKind.Absolute,out var uri)?uri.Host:src.Url;
            var meta=string.IsNullOrWhiteSpace(src.Engine)?host:$"{host} · {src.Engine}";
            var titleText=Label(src.Title,13.5,Ink,FontWeight.Medium);
            titleText.TextWrapping=TextWrapping.NoWrap;
            var metaText=Label(meta,12,Muted);
            var textCol=Col(2,titleText,metaText);
            if(!string.IsNullOrWhiteSpace(src.Snippet))
            {
                var snippet=Label(src.Snippet,12.5,Muted);
                snippet.TextWrapping=TextWrapping.Wrap;
                snippet.MaxLines=2;
                textCol.Children.Add(snippet);
            }

            var extIcon=Icon("external",13,Muted);
            extIcon.Margin=new(Space.Sm,3,0,0);
            extIcon.VerticalAlignment=VerticalAlignment.Top;
            var row=Cells("Auto,*,Auto","Auto",(indexBadge,0,0),(textCol,1,0),(extIcon,2,0));
            var url=src.Url;
            var btn=ButtonOf(row,()=>OpenExternalUrl(url),src.Url,$"SourceItem:{i}");
            btn.HorizontalAlignment=HorizontalAlignment.Stretch;
            btn.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            btn.Padding=new(Space.Sm,6);
            btn.CornerRadius=new(Space.RadiusSm);
            items.Children.Add(btn);
        }

        var body=Card(items,Space.RadiusMd,Subtle);
        body.Name="SourcesBody";
        body.Padding=new(Space.Sm,Space.Sm);
        body.BorderBrush=Line;
        body.BorderThickness=new(1);
        body.IsVisible=startExpanded;

        var chevron=Icon("down",13,Muted);
        chevron.Margin=new(0,1,0,0);
        void Sync()=>chevron.RenderTransform=new RotateTransform(body.IsVisible?180:0);
        Sync();
        var headerText=Label($"参考来源 · {sources.Count} 篇",13,Muted,FontWeight.Medium);
        var toggle=ButtonOf(Row(6,Icon("globe",14,Accent),headerText,chevron),()=>
        {
            body.IsVisible=!body.IsVisible;
            Sync();
        },"展开或收起联网参考来源","SourcesToggle");
        toggle.Padding=new(Space.Sm,5);
        toggle.Margin=new(-Space.Sm,0,0,0);
        toggle.HorizontalAlignment=HorizontalAlignment.Left;
        return Col(6,toggle,body);
    }

    private static string ToolIconKey(string toolName) => toolName.ToLowerInvariant() switch
    {
        "math_verify" => "math",
        "web_search" or "native_web_search" => "globe",
        "read_webpage" => "doc",
        "recall_memory" or "save_mistake" or "save_memory" => "book",
        _ => "plug"
    };

    private static string FormatDuration(int elapsedMs) => elapsedMs switch
    {
        <= 0 => "",
        < 1000 => $"{elapsedMs}ms",
        _ => $"{elapsedMs / 1000.0:0.0}s"
    };

    internal static void OpenExternalUrl(string url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri) ||
            (uri.Scheme!=Uri.UriSchemeHttp && uri.Scheme!=Uri.UriSchemeHttps))
            return;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute=true }); }
        catch { }
    }

    public void Dispose()
    {
        timer.Stop();timer.Tick-=Tick;clock.Stop();
        caption.Foreground=Gold;
        liveTimelineLabel.Foreground=Muted;
    }
}
