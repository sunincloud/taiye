using Taiye.AI;
using System.Text;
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
    private CancellationTokenSource? request;
    private ResponseStatus? running;
    private Button? retryButton;
    private readonly Queue<Entry> drafts = new();
    private readonly Button switchDraft;
    private void StopRequest()
    {
        running?.Dispose();request?.Cancel();
    }
    private void SetEmpty()
    {
        PositionComposer(messages.Children.Count==0);
        titleText.Text=string.IsNullOrEmpty(current.Title)?"新对话":current.Title;
    }
    private void Switch(Chat chat)
    {
        activeFlyout?.Hide();StopRequest();request=null;running=null;RevealChat();Dismiss();current=chat;
        drafts.Clear();input.Text="";Attach(null);messages.Children.Clear();retryButton=null;
        if(chat.Messages.Count==0) { filter.Text="";filter.IsVisible=false; }
        for(int i=0;i<chat.Messages.Count;i++)
        {
            var entry=chat.Messages[i];
            messages.Children.Add(entry.Role=="user"?Question(entry):Answer(entry));
        }
        SetEmpty();PopulateHistory();RefreshContextMeter();Scroll();
    }
    private void Scroll()=>Dispatcher.UIThread.Post(feed.ScrollToEnd,DispatcherPriority.Loaded);
    private Control Question(Entry entry)
    {
        var parts=Col(6);
        var imgs=entry.AllImages();
        if(imgs.Count>0)
        {
            var imgWrap=new WrapPanel { Orientation=Orientation.Horizontal, ItemSpacing=6, LineSpacing=6 };
            foreach(var src in imgs)
            {
                var captured=src;
                try
                {
                    var b=ButtonOf(new Image { Source=Decode(captured), MaxWidth=imgs.Count>1?160:235, MaxHeight=146, Stretch=Stretch.Uniform },()=>ShowImage(captured),"查看原图");
                    b.Padding=new(0);imgWrap.Children.Add(b);
                }
                catch {imgWrap.Children.Add(Label("图片不可用",13,Muted));}
            }
            parts.Children.Add(imgWrap);
        }
        if(entry.Documents is { Count:>0 })
        {
            var docRow=new WrapPanel { Orientation=Orientation.Horizontal, ItemSpacing=6, LineSpacing=6 };
            foreach(var d in entry.Documents)
            {
                var chip=Card(Row(5,Icon("doc",14,Accent),Label($"{d.Name} · {d.Kind}",12,Ink)),8,Surface);
                chip.Padding=new(8,4);
                docRow.Children.Add(chip);
            }
            parts.Children.Add(docRow);
        }
        if(entry.Text.Length>0) parts.Children.Add(Paragraph(entry.Text));
        var bubble=Card(parts,16,Selected);bubble.CornerRadius=new(16,16,4,16);bubble.Padding=new(16,12);bubble.Margin=new(48,0,0,0);
        bubble.HorizontalAlignment=HorizontalAlignment.Right;

        var editBtn=IconButton("edit","编辑此消息并从此处重新生成",()=>EditAndBranch(entry),size:14,color:Muted);
        editBtn.Width=editBtn.Height=28;
        editBtn.HorizontalAlignment=HorizontalAlignment.Right;
        editBtn.Margin=new(0,2,2,0);
        return Col(2,bubble,editBtn);
    }
    private void EditAndBranch(Entry target)
    {
        if(request!=null) return;
        int idx=current.Messages.IndexOf(target);
        if(idx<0) return;
        var editor=new TextBox { Text=target.Text, AcceptsReturn=true, TextWrapping=TextWrapping.Wrap, MinHeight=84, MaxHeight=220, CornerRadius=new(10) };
        Modal("编辑消息并重新生成",Col(8,Label("将保留此条之前的上下文，并基于修改后的内容重新回答。",13,Muted),editor),Primary("重新发送",()=>{
            var updated=editor.Text?.Trim()??"";
            if(updated.Length==0 && target.AllImages().Count==0 && target.Documents is not { Count:>0 }) return;
            Dismiss();
            var edited=target with { Text=updated };
            if(idx<current.Messages.Count)
                current.Messages.RemoveRange(idx,current.Messages.Count-idx);
            messages.Children.Clear();
            foreach(var m in current.Messages) messages.Children.Add(m.Role=="user"?Question(m):Answer(m));
            SaveHistory();
            RunQuestion(edited,false);
        }));
        editor.Focus();
    }
    private static SelectableTextBlock Paragraph(string s) => new()
        {Text=s,FontSize=15,LineHeight=25,Foreground=Ink,TextWrapping=TextWrapping.Wrap};
    private async void Copy(string text)
    {
        try {if(Clipboard!=null) {await Clipboard.SetTextAsync(text);Notify("已复制");} }
        catch {Notify("无法访问剪贴板");}
    }
    private WidgetHost CreateWidgetHost(IReadOnlyList<SearchSource>? sources=null) => new(
        OnCopy: Copy,
        OnZoom: content => ShowOverlay(ButtonOf(content, Dismiss, "点击关闭放大预览").Center()),
        OnAiCheck: CheckQuizAnswer,
        Sources: sources);

    private void CheckQuizAnswer(QuizWidget.AiCheckRequest req)
    {
        if (request != null || !Configured()) return;
        var sb = new StringBuilder();
        sb.AppendLine("请批改我的作答，指出正确与错误之处，并给出改进建议：");
        sb.AppendLine("【题目】" + req.QuestionPrompt);
        sb.AppendLine("【我的解答】" + req.StudentAnswer);
        if (!string.IsNullOrWhiteSpace(req.GradingHint))
            sb.AppendLine("【批改要点】" + req.GradingHint);
        var imgs = req.IncludeCurrentAttachment ? attachments.ToList() : [];
        if (imgs.Count > 0) Attach(null);
        RunQuestion(new Entry("user", sb.ToString().Trim(), imgs.FirstOrDefault(), Images: imgs.Count > 1 ? imgs : null), false);
    }

    private Button SpeakButton(string text)
    {
        var speak = IconButton("volume", "朗读回答", () => { }, "SpeakAnswer", size: 16, color: Muted);
        speak.Width = speak.Height = 32;
        bool active = false;
        void Sync()
        {
            speak.Content = Icon(active ? "stop" : "volume", 16, active ? Accent : Muted);
            ToolTip.SetTip(speak, active ? "停止朗读" : "朗读回答");
        }
        speak.Click += async (_, _) =>
        {
            if (active) { voicePlayer.Stop(); return; }
            active = true;
            Sync();
            Func<string, CancellationToken, Task<byte[]>>? cloud = cloudTts && service.Ready
                ? (spoken, ct) => service.Solver(http).SpeakAsync(spoken, ct)
                : null;
            await voicePlayer.SpeakAsync(text, cloud);
            active = false;
            Sync();
        };
        return speak;
    }

    private void QuoteForFollowUp(Entry entry)
    {
        var lines=entry.Text.Split('\n',StringSplitOptions.RemoveEmptyEntries)
            .Select(l=>l.Trim()).Where(l=>!l.StartsWith("```")).Take(3);
        var excerpt=string.Join(" ",lines);
        if(excerpt.Length>120) excerpt=excerpt[..120]+"…";
        var prefix=$"> {excerpt}\n\n针对上面这一段，请进一步解释：";
        input.Text=string.IsNullOrWhiteSpace(input.Text)?prefix:prefix+"\n"+input.Text;
        input.CaretIndex=input.Text.Length;
        input.Focus();
    }

    private void SaveAnswerToMistakeBook(Entry answerEntry)
    {
        int idx=current.Messages.IndexOf(answerEntry);
        var question=idx>0?current.Messages[idx-1].Text:current.Title;
        if(string.IsNullOrWhiteSpace(question)) question="课堂/解题记录";
        var summary=answerEntry.Text.ReplaceLineEndings(" ").Trim();
        if(summary.Length>160) summary=summary[..160]+"…";
        LearningMemory.AddMistake(memorySnapshot,"综合",
            string.IsNullOrWhiteSpace(current.Title)?"重点复习":current.Title,
            question.Length>160?question[..160]+"…":question,
            "手动收藏，待间隔复习巩固",
            summary);
        SaveMemory();
        Notify("已收藏到 SM-2 错题本");
    }

    private async void ExportMarkdownFile(string suggestedName, string markdown)
    {
        try
        {
            var file=await StorageProvider.SaveFilePickerAsync(new()
            {
                Title="导出 Markdown 文档",
                SuggestedFileName=suggestedName,
                DefaultExtension="md",
                FileTypeChoices=[new Avalonia.Platform.Storage.FilePickerFileType("Markdown") { Patterns=["*.md"] }]
            });
            if(file==null) return;
            await using var stream=await file.OpenWriteAsync();
            await using var writer=new StreamWriter(stream,Encoding.UTF8);
            await writer.WriteAsync(markdown);
            Notify("已导出 Markdown 文件");
        }
        catch { Notify("导出失败，请检查目标路径权限"); }
    }

    private void ExportChatMarkdown(Chat chat)
    {
        var sb=new StringBuilder();
        sb.AppendLine($"# {(string.IsNullOrWhiteSpace(chat.Title)?"太爷学习笔记":chat.Title)}");
        sb.AppendLine($"> 导出时间：{DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();
        foreach(var m in chat.Messages)
        {
            sb.AppendLine(m.Role=="user"?"## 提问":"## 解答");
            sb.AppendLine();
            sb.AppendLine(m.Text);
            if(m.Sources is { Count:>0 })
            {
                sb.AppendLine();
                sb.AppendLine("**参考来源**");
                for(int i=0;i<m.Sources.Count;i++)
                    sb.AppendLine($"- [{i+1}] [{m.Sources[i].Title}]({m.Sources[i].Url})");
            }
            sb.AppendLine();
        }
        var safeName=string.Concat((string.IsNullOrWhiteSpace(chat.Title)?"taiye-notes":chat.Title)
            .Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c));
        ExportMarkdownFile(safeName,sb.ToString());
    }

    private StackPanel BuildAnswerActions(Entry entry)
    {
        var copy=IconButton("copy","复制回答",()=>Copy(entry.Text),size:16,color:Muted);
        var quote=IconButton("quote","引用此回答继续追问",()=>QuoteForFollowUp(entry),"QuoteAnswer",size:15,color:Muted);
        var bookmark=IconButton("book","收藏到 SM-2 错题本",()=>SaveAnswerToMistakeBook(entry),"BookmarkMistake",size:15,color:Muted);
        var export=IconButton("download","导出此条回答为 Markdown",()=>ExportMarkdownFile("taiye-answer",entry.Text),"ExportAnswer",size:15,color:Muted);
        copy.Width=copy.Height=quote.Width=quote.Height=bookmark.Width=bookmark.Height=export.Width=export.Height=32;
        var actions=Row(Space.Xs,copy,SpeakButton(entry.Text),quote,bookmark,export);
        actions.Margin=new(-8,2,0,0);
        if(ReferenceEquals(current.Messages.LastOrDefault(),entry) && current.Messages.Count>=2)
        {
            retryButton=IconButton("retry","重新生成最后一条回答",()=>Retry(entry),"RetryAnswer",size:16,color:Muted);
            retryButton.Width=retryButton.Height=32;
            actions.Children.Add(retryButton);
        }
        return actions;
    }

    private Control Answer(Entry entry,Control? runInfo=null)
    {
        var column=Col(Space.Md-2);
        if(runInfo!=null) column.Children.Add(runInfo);
        var host=CreateWidgetHost(entry.Sources);
        column.Children.Add(AgentPartBuilder.BuildCompletedTurn(entry,host,autoFold));
        column.Children.Add(BuildAnswerActions(entry));
        return column;
    }
    private Control FinalizeStreamedAnswer(Entry entry,Control runInfo)
    {
        var column=Col(Space.Md-2);
        column.Children.Add(runInfo);
        var host=CreateWidgetHost(entry.Sources);
        column.Children.Add(AgentPartBuilder.BuildCompletedTurn(entry,host,autoFold));
        column.Children.Add(BuildAnswerActions(entry));
        return column;
    }
    private void Retry(Entry entry)
    {
        if(request!=null || current.Messages.Count<2 || !ReferenceEquals(current.Messages[^1],entry)) return;
        if(!Configured()) return;
        RunQuestion(current.Messages[^2],true);
    }
    private bool Configured()
    {
        if(!service.Ready)
        {
            Settings(true);
            Notify("请先配置服务地址与 API 密钥");
            return false;
        }
        if(service.Model.Length>0) return true;
        ChooseModel();
        return false;
    }
    private void Submit()
    {
        if(request!=null) {StopRequest();return;}
        string text=input.Text?.Trim()??"";
        if((text.Length==0 && !HasAttachments) || !Configured()) return;
        var imgs=attachments.ToList();
        var docs=attachedDocs.ToList();
        RunQuestion(new Entry("user",text,imgs.FirstOrDefault(),
            Images:imgs.Count>1?imgs:null,
            Documents:docs.Count>0?docs:null),false);
    }
    private void RestoreDraft(Entry entry)
    {
        // A question and its attachments belong together, even if the next draft is already being edited.
        if(HasAttachments || !string.IsNullOrWhiteSpace(input.Text))
        {
            var curImgs=attachments.ToList();
            var curDocs=attachedDocs.ToList();
            drafts.Enqueue(new Entry("user",input.Text??"",curImgs.FirstOrDefault(),
                Images:curImgs.Count>1?curImgs:null,
                Documents:curDocs.Count>0?curDocs:null));
        }
        input.Text=entry.Text;
        AttachMany(entry.AllImages(),entry.Documents);
        input.Focus();
    }
    private void SwitchDraft()
    {
        if(request==null && drafts.TryDequeue(out var next)) RestoreDraft(next);
    }
    private static Turn ToWireTurn(Entry m)
    {
        var sb=new StringBuilder();
        if(m.Documents is { Count:>0 })
        {
            foreach(var d in m.Documents)
            {
                sb.AppendLine($"【附带文档：{d.Name}（{d.Kind}）】");
                sb.AppendLine(d.ExtractedText);
                sb.AppendLine("【文档结束】");
            }
        }
        if(m.Text.Length>0) sb.Append(m.Text);
        else if(m.AllImages().Count>0) sb.Append("请解答图中的题目。");
        else if(m.Documents is { Count:>0 }) sb.Append("请阅读并分析上述附带文档。");
        var imgs=m.AllImages();
        return new Turn(m.Role,sb.ToString(),imgs.FirstOrDefault(),imgs.Count>1?imgs:null);
    }
    private List<AgentTool> BuildAgentTools(WebSearchOptions webOpts, List<AgentTool> mcpTools, DeepSeekWebTools? deepSeekWeb = null)
    {
        var list=new List<AgentTool>
        {
            BuiltInAgentTools.MathVerify(),
            BuiltInAgentTools.ReadWebPageTool(http,deepSeekWeb),
            BuiltInAgentTools.UpdatePlanTool(),
            BuiltInAgentTools.RecallMemoryTool(topic=>LearningMemory.Recall(memorySnapshot,topic)),
            BuiltInAgentTools.SaveMistakeTool((subj,topic,q,cause,tip)=>{
                LearningMemory.AddMistake(memorySnapshot,subj,topic,q,cause,tip);
                Dispatcher.UIThread.Post(SaveMemory);
                return $"已将【{subj} · {topic}】归档到本地 SM-2 错题本。";
            }),
            BuiltInAgentTools.SaveMemoryTool((cat,content)=>{
                var msg=LearningMemory.AddOrUpdateFact(memorySnapshot,cat,content);
                Dispatcher.UIThread.Post(SaveMemory);
                return msg;
            })
        };
        if(webOpts.Enabled)
            list.Add(BuiltInAgentTools.WebSearchTool(http,webOpts,deepSeekWeb));
        foreach(var t in mcpTools)
            list.Add(t with { RequiresApproval=mcpRequireApproval });
        return list;
    }
    private async void RunQuestion(Entry entry,bool retry)
    {
        var chat=current;
        var memorySummary=LearningMemory.BuildPromptSummary(memorySnapshot);
        var rawTurns=new List<Turn> {new("system",TutorPrompt.Build(mode,memorySummary,agentToolsEnabled))};
        int previous=chat.Messages.Count-(retry?2:0);
        foreach(var m in chat.Messages.Take(previous).Append(entry))
            rawTurns.Add(ToWireTurn(m));
        var (turns,wasCompacted,_)=ContextManager.Compact(rawTurns);

        using var cts=new CancellationTokenSource();request=cts;
        var chosen=service;
        if(retryButton!=null) retryButton.IsVisible=false;
        Control? last=null;
        if(retry)
        {
            last=messages.Children.Last();messages.Children.Remove(last);RefreshControls();
        }
        else
        {
            input.Text="";Attach(null);input.Focus();messages.Children.Add(Question(entry));
        }
        using var progress=new ResponseStatus();running=progress;
        using var liveAgent=new LiveAgentStreamView(CreateWidgetHost(),Copy);
        var pending=Col(Space.Sm,progress.View,liveAgent.View);messages.Children.Add(pending);SetEmpty();Scroll();
        RefreshContextMeter("思考中…");
        var answer=new StringBuilder();
        var reasoning=new StringBuilder();
        var traceNodes=new List<TraceNode>();
        var currentThoughtSegment=new StringBuilder();
        var currentTextSegment=new StringBuilder();
        var thoughtWatch=new System.Diagnostics.Stopwatch();
        void FlushThoughtSegment()
        {
            thoughtWatch.Stop();
            var t=currentThoughtSegment.ToString().Trim();
            if(t.Length>0) traceNodes.Add(new TraceNode("thought",t,ElapsedMs:(int)thoughtWatch.ElapsedMilliseconds));
            currentThoughtSegment.Clear();
            thoughtWatch.Reset();
        }
        void FlushTextSegment()
        {
            var t=currentTextSegment.ToString().Trim();
            if(t.Length>0) traceNodes.Add(new TraceNode("text",t));
            currentTextSegment.Clear();
        }
        var sources=new List<SearchSource>();
        var seenSourceUrls=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var recordedSteps=new List<AgentStepRecord>();
        TokenUsage? finalUsage=null;
        void AddSource(WebSearchSource src)
        {
            if(seenSourceUrls.Add(src.Url))
                sources.Add(new SearchSource(src.Title,src.Url,src.Snippet,src.Engine));
        }
        var webOpts=CurrentWebSearchOptions();
        bool forcedSearch=forceWebSearch;
        string? searchLabel=null;
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(cts.Token,timeout.Token);

        var solver=chosen.Solver(http);
        var deepSeekWeb=webOpts.Mode==WebSearchMode.Local?null:solver.CreateDeepSeekWebTools();
        IReadOnlyList<AgentTool>? activeTools=null;
        if(agentToolsEnabled)
        {
            var mcpTools=mcpServers.Any(s=>s.Enabled)
                ? (await mcpHost.EnsureConnectedToolsAsync(mcpServers,linked.Token)).ToList()
                : [];
            activeTools=BuildAgentTools(webOpts,mcpTools,deepSeekWeb);
        }

        async Task PrepareLocalSearchAsync(bool force,CancellationToken token)
        {
            var query=LocalWebSearch.BuildQuery(turns);
            if(string.IsNullOrWhiteSpace(query)) return;
            if(!force && !LocalWebSearch.NeedsWebSearch(query)) return;
            var sw=System.Diagnostics.Stopwatch.StartNew();
            RefreshContextMeter("本地检索中…");
            liveAgent.UpdateStep(new AgentStepInfo("web_search","本地联网搜索",$"正在检索「{query}」…",InProgress:true,Input:query,BatchId:0,CallId:"local_pre_search"));
            var searchResult=await new LocalWebSearch(http).SearchAsync(query,webOpts,token);
            sw.Stop();
            int ms=(int)sw.ElapsedMilliseconds;
            if(searchResult.Sources.Count>0)
            {
                foreach(var s in searchResult.Sources) AddSource(s);
                turns[0]=turns[0] with { Text=turns[0].Text+"\n\n"+searchResult.ContextPrompt };
                searchLabel=(force?"强制本地搜索 · ":"自主本地搜索 · ")+searchResult.EngineSummary;
                var sum=$"检索到 {searchResult.Sources.Count} 篇网页（{searchResult.EngineSummary}）";
                liveAgent.UpdateStep(new AgentStepInfo("web_search","本地联网搜索",sum,InProgress:false,Succeeded:true,Input:query,ElapsedMs:ms,CallId:"local_pre_search"));
                recordedSteps.Add(new AgentStepRecord("web_search","本地联网搜索",sum,true,query,null,ms));
                traceNodes.Add(new TraceNode("tool",sum,"web_search","本地联网搜索",query,null,true,ms));
            }
            else
            {
                liveAgent.UpdateStep(new AgentStepInfo("web_search","本地联网搜索","未检索到相关网页",InProgress:false,Succeeded:false,Input:query,ElapsedMs:ms,CallId:"local_pre_search"));
                if(force)
                {
                    searchLabel="本地搜索（无结果）";
                    Notify("未检索到相关网页，将基于模型知识直接回答");
                }
            }
        }
        Task<ApprovalDecision> RequestApprovalOnUiAsync(AgentApprovalRequest req,CancellationToken token)
        {
            var outer=new TaskCompletionSource<ApprovalDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
            Dispatcher.UIThread.Post(async ()=>
            {
                try
                {
                    RefreshContextMeter("等待审批");
                    Scroll();
                    var decision=await liveAgent.RequestApprovalAsync(req,token);
                    outer.TrySetResult(decision);
                }
                catch(OperationCanceledException) { outer.TrySetCanceled(token); }
                catch(Exception ex) { outer.TrySetException(ex); }
            });
            return outer.Task;
        }
        async Task ConsumeStreamAsync(Solver solver,WebSearchOptions streamSearchOpts,CancellationToken token)
        {
            await foreach(var chunk in solver.SolveAgentAsync(chosen.Details??new ModelInfo(chosen.Model),turns,token,chosen.Selection,streamSearchOpts,activeTools,maxSteps:10,approveTool:RequestApprovalOnUiAsync))
            {
                token.ThrowIfCancellationRequested();
                bool follow=feed.Extent.Height-feed.Viewport.Height-feed.Offset.Y<60;
                if(chunk.Source is { } src)
                {
                    AddSource(src);
                    if(webOpts.Mode==WebSearchMode.Native)
                    {
                        liveAgent.UpdateStep(new AgentStepInfo(
                            "native_web_search","模型内置搜索",$"已检索到 {sources.Count} 篇参考来源",
                            InProgress:false,Succeeded:true,CallId:"native_web_search",
                            Sources:sources.Select(s=>new WebSearchSource(s.Title,s.Url,s.Snippet,s.Engine)).ToList()));
                    }
                    continue;
                }
                if(chunk.Step is { } st)
                {
                    if(st.Tool=="native_web_search")
                    {
                        // Server-side search citations may arrive mid-stream or on the final SSE chunk;
                        // update the live Process Region row in-place (strictly ABOVE answer) without splitting answer text!
                        var keyed=st with { CallId="native_web_search" };
                        liveAgent.UpdateStep(keyed);
                        if(!st.InProgress && !traceNodes.Any(n=>n.Kind=="tool" && n.Tool=="native_web_search"))
                            traceNodes.Insert(0,new TraceNode("tool",st.Summary,st.Tool,st.Label,st.Input,st.Detail,st.Succeeded,st.ElapsedMs,st.BatchId,st.RawInput,st.ApprovalStatus));
                        continue;
                    }
                    FlushThoughtSegment();
                    FlushTextSegment();
                    liveAgent.UpdateStep(st);
                    if(st.InProgress) progress.SetSearching($"正在执行 {st.Label}…");
                    else progress.EndSearching();
                    RefreshContextMeter(st.ApprovalStatus=="pending"?"等待审批":st.InProgress?$"执行 {st.Label}":"整理结果…");
                    if(!st.InProgress)
                    {
                        if(st.Tool.Equals("update_plan",StringComparison.OrdinalIgnoreCase))
                        {
                            traceNodes.Add(new TraceNode("plan",st.Summary,st.Tool,st.Label,st.Input,st.Detail,st.Succeeded,st.ElapsedMs,st.BatchId,st.RawInput,st.ApprovalStatus));
                        }
                        else
                        {
                            recordedSteps.Add(new AgentStepRecord(st.Tool,st.Label,st.Summary,st.Succeeded,st.Input,st.Detail,st.ElapsedMs));
                            traceNodes.Add(new TraceNode("tool",st.Summary,st.Tool,st.Label,st.Input,st.Detail,st.Succeeded,st.ElapsedMs,st.BatchId,st.RawInput,st.ApprovalStatus));
                        }
                    }
                    if(follow) Scroll();
                    continue;
                }
                if(chunk.Usage is { } u) { finalUsage=u; continue; }
                if(chunk.IsReasoning)
                {
                    FlushTextSegment();
                    if(!thoughtWatch.IsRunning) thoughtWatch.Start();
                    reasoning.Append(chunk.Text);
                    currentThoughtSegment.Append(chunk.Text);
                    liveAgent.AppendReasoning(chunk.Text);
                    RefreshContextMeter("思考中…");
                }
                else
                {
                    FlushThoughtSegment();
                    if(answer.Length==0) progress.BeginWriting(autoFold);
                    answer.Append(chunk.Text);
                    currentTextSegment.Append(chunk.Text);
                    liveAgent.AppendText(chunk.Text);
                    RefreshContextMeter("输出中…");
                }
                if(follow) Scroll();
            }
        }
        try
        {
            if(webOpts.Mode==WebSearchMode.Local)
            {
                await PrepareLocalSearchAsync(forcedSearch,linked.Token);
                await ConsumeStreamAsync(solver,WebSearchOptions.Disabled,linked.Token);
            }
            else if(webOpts.Mode is WebSearchMode.Native or WebSearchMode.Auto)
            {
                var baseSystem=turns[0].Text;
                bool agentWebLoop=webOpts.Mode==WebSearchMode.Auto && agentToolsEnabled && activeTools?.Any(t=>t.Name=="web_search")==true;
                if(forcedSearch)
                {
                    turns[0]=turns[0] with
                    {
                        Text=baseSystem+(agentWebLoop
                            ? "\n\n【强制联网指令】用户要求本次回答必须先调用 `web_search`（必要时配合 `read_webpage` 精读关键链接）核实最新事实、数据或来源后再作答。"
                            : "\n\n【强制联网指令】用户要求本次回答必须先通过联网搜索核实最新事实、数据或来源后再作答。")
                    };
                }
                searchLabel=agentWebLoop
                    ? (forcedSearch?"强制":"自主")+(deepSeekWeb!=null?" · DeepSeek 官方搜索（多步）":" · Agent 多步联网")
                    : (forcedSearch?"强制":"自主")+" · "+NativeWebSearch.DescribeProfile(chosen.Provider,chosen.Address,chosen.Model);
                if(!agentWebLoop && (webOpts.Mode==WebSearchMode.Native || forcedSearch))
                {
                    // Tentatively display the native server-search row in Process Region while waiting;
                    // backfilled in-place with citations when the server emits them, or cleanly omitted if 0 sources return.
                    liveAgent.UpdateStep(new AgentStepInfo(
                        "native_web_search","模型内置搜索",
                        forcedSearch?"服务端强制联网检索中（等待引用回填）…":"服务端内置联网就绪，按需检索中…",
                        InProgress:true,Succeeded:true,CallId:"native_web_search"));
                }
                try
                {
                    await ConsumeStreamAsync(solver,webOpts,linked.Token);
                }
                catch(WebSearchRejectedException) when(webOpts.Mode==WebSearchMode.Auto && answer.Length==0 && reasoning.Length==0)
                {
                    turns[0]=turns[0] with { Text=baseSystem };
                    searchLabel=null;
                    if(forcedSearch) Notify("当前接口不支持原生联网，已自动切换本地免费搜索");
                    await PrepareLocalSearchAsync(forcedSearch,linked.Token);
                    await ConsumeStreamAsync(solver,WebSearchOptions.Disabled,linked.Token);
                }
            }
            else
            {
                await ConsumeStreamAsync(solver,WebSearchOptions.Disabled,linked.Token);
            }
            linked.Token.ThrowIfCancellationRequested();
            liveAgent.Finish();
            FlushThoughtSegment();
            FlushTextSegment();
            if(string.IsNullOrWhiteSpace(answer.ToString())) throw new InvalidDataException();
            var infoParts=new List<string> { chosen.Profile.HasOptions?"思考 · "+Level(chosen):"标准配置" };
            if(!string.IsNullOrEmpty(searchLabel)) infoParts.Add(searchLabel);
            if(recordedSteps.Count>0) infoParts.Add($"Agent {recordedSteps.Count} 步工具");
            if(finalUsage is { TotalTokens:>0 } usage)
                infoParts.Add($"{(usage.Estimated?"约 ":"")}{usage.TotalTokens:N0} tokens");
            if(wasCompacted) infoParts.Add("已压缩上下文");
            var levelLabel=string.Join("   ·   ",infoParts);
            var summary=progress.Finish(chosen.Model,levelLabel,autoFold);
            var thought=reasoning.ToString().Trim();
            var result=new Entry("assistant",answer.ToString(),
                Reasoning:thought.Length>0?thought:null,
                Sources:sources.Count>0?sources:null,
                AgentSteps:recordedSteps.Count>0?recordedSteps:null,
                UsageSummary:levelLabel,
                Trace:traceNodes.Count>0?traceNodes:null);
            if(retry) chat.Messages[^1]=result;
            else {chat.Messages.Add(entry);chat.Messages.Add(result);}
            if(chat.Title.Length==0)
            {
                var shortText=entry.Text.ReplaceLineEndings(" ");
                chat.Title=entry.Text.Length>0?string.Concat(shortText.EnumerateRunes().Take(26))
                    :entry.Documents is { Count:>0 }?entry.Documents[0].Name:"图片解题";
            }
            chat.Updated=DateTime.Now;if(!chats.Contains(chat)) chats.Add(chat);
            messages.Children.Remove(pending);
            messages.Children.Add(FinalizeStreamedAnswer(result,summary));
            if(!retry && !HasAttachments && string.IsNullOrWhiteSpace(input.Text) && drafts.TryDequeue(out var next))
                RestoreDraft(next);
            SetEmpty();SaveHistory();PopulateHistory();RefreshContextMeter();
            if(feed.Extent.Height-feed.Viewport.Height-feed.Offset.Y<60) Scroll();
        }
        catch(Exception ex)
        {
            if(request!=cts) return;
            messages.Children.Remove(pending);
            if(retryButton!=null) retryButton.IsVisible=true;
            if(last!=null) messages.Children.Add(last);
            else
            {
                messages.Children.RemoveAt(messages.Children.Count-1);
                RestoreDraft(entry);
            }
            SetEmpty();
            Notify(ex switch {OperationCanceledException=>cts.IsCancellationRequested?"已停止回答":"等待超时，请重试",
                HttpRequestException or ArgumentException=>ex.Message,_=>"未收到有效回答，请重试或更换模型"});
        }
        finally { if(request==cts) {request=null;running=null;RefreshControls();} }
    }
}
