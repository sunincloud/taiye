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
        StopRequest();request=null;running=null;RevealChat();Dismiss();current=chat;
        drafts.Clear();input.Text="";Attach(null);messages.Children.Clear();retryButton=null;
        if(chat.Messages.Count==0) { filter.Text="";filter.IsVisible=false; }
        foreach(var entry in chat.Messages) messages.Children.Add(entry.Role=="user"?Question(entry):Answer(entry));
        SetEmpty();PopulateHistory();Scroll();
    }
    private void Scroll()=>Dispatcher.UIThread.Post(feed.ScrollToEnd,DispatcherPriority.Loaded);
    private Control Question(Entry entry)
    {
        var parts=Col(6);
        if(entry.Image is { } src)
        {
            try
            {
                var b=ButtonOf(new Image { Source=Decode(src), MaxWidth=235, MaxHeight=146, Stretch=Stretch.Uniform },()=>ShowImage(src),"查看原图");
                b.Padding=new(0);parts.Children.Add(b);
            }
            catch {parts.Children.Add(Label("图片不可用",13,Muted));}
        }
        if(entry.Text.Length>0) parts.Children.Add(Paragraph(entry.Text));
        var bubble=Card(parts,17,Light);bubble.Padding=new(15,10);bubble.Margin=new(38,0,0,0);
        bubble.HorizontalAlignment=HorizontalAlignment.Right;return bubble;
    }
    private static SelectableTextBlock Paragraph(string s) => new()
        {Text=s,FontSize=15,LineHeight=25,Foreground=Ink,TextWrapping=TextWrapping.Wrap};
    private async void Copy(string text)
    {
        try {if(Clipboard!=null) {await Clipboard.SetTextAsync(text);Notify("已复制");} }
        catch {Notify("无法访问剪贴板");}
    }
    private Control Answer(Entry entry,Control? runInfo=null)
    {
        var column=Col(9);
        if(runInfo!=null) column.Children.Add(runInfo);
        foreach(var block in RichText.Blocks(entry.Text)) column.Children.Add(block);
        var actions=Row(2,IconButton("copy","复制回答",()=>Copy(entry.Text)));
        if(ReferenceEquals(current.Messages.LastOrDefault(),entry) && current.Messages.Count>=2)
            actions.Children.Add(retryButton=IconButton("retry","重新生成最后一条回答",()=>Retry(entry),"RetryAnswer"));
        column.Children.Add(actions);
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
        if(secret.Length>0 && endpoint.Length>0) return true;
        Settings(true);Notify("请先填写服务地址与 API 密钥");return false;
    }
    private void Submit()
    {
        if(request!=null) {StopRequest();return;}
        string text=input.Text?.Trim()??"";
        if((text.Length==0 && attachment==null) || !Configured()) return;
        RunQuestion(new Entry("user",text,attachment),false);
    }
    private void RestoreDraft(Entry entry)
    {
        // A question and its image belong together, even if the next draft is already being edited.
        if(attachment!=null || !string.IsNullOrWhiteSpace(input.Text))
            drafts.Enqueue(new Entry("user",input.Text??"",attachment));
        input.Text=entry.Text;
        Attach(entry.Image);
        input.Focus();
    }
    private void SwitchDraft()
    {
        if(request==null && drafts.TryDequeue(out var next)) RestoreDraft(next);
    }
    private async void RunQuestion(Entry entry,bool retry)
    {
        var chat=current;
        var turns=new List<Turn> {new("system",TutorPrompt.Build(mode))};
        int previous=chat.Messages.Count-(retry?2:0);
        foreach(var m in chat.Messages.Take(previous).Append(entry))
            turns.Add(new Turn(m.Role,m.Text.Length==0?"请解答图中的题目。":m.Text,m.Image));
        using var cts=new CancellationTokenSource();request=cts;
        var chosen=model;var strength=effort;bool useEffort=sendEffort;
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
        var live=Paragraph("");live.IsVisible=false;
        var pending=Col(8,progress.View,live);messages.Children.Add(pending);SetEmpty();Scroll();
        var answer=new StringBuilder();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(cts.Token,timeout.Token);
        try
        {
            var solver=new Solver(http,endpoint,secret);
            await foreach(var token in solver.SolveAsync(chosen,turns,linked.Token,useEffort?EffortIds[strength]:null))
            {
                linked.Token.ThrowIfCancellationRequested();
                bool follow=feed.Extent.Height-feed.Viewport.Height-feed.Offset.Y<60;
                if(answer.Length==0) progress.BeginWriting();
                answer.Append(token);live.IsVisible=true;live.Text=answer.ToString();
                if(follow) Scroll();
            }
            linked.Token.ThrowIfCancellationRequested();
            if(string.IsNullOrWhiteSpace(answer.ToString())) throw new InvalidDataException();
            var summary=progress.Finish(ModelName(chosen),useEffort?"思考强度："+Levels[strength]:"模型默认强度",autoFold);
            var result=new Entry("assistant",answer.ToString());
            if(retry) chat.Messages[^1]=result;
            else {chat.Messages.Add(entry);chat.Messages.Add(result);}
            if(chat.Title.Length==0)
            {
                var shortText=entry.Text.ReplaceLineEndings(" ");
                chat.Title=entry.Text.Length==0?"图片解题":string.Concat(shortText.EnumerateRunes().Take(26));
            }
            chat.Updated=DateTime.Now;if(!chats.Contains(chat)) chats.Add(chat);
            messages.Children.Remove(pending);messages.Children.Add(Answer(result,summary));
            if(!retry && attachment==null && string.IsNullOrWhiteSpace(input.Text) && drafts.TryDequeue(out var next))
                RestoreDraft(next);
            SetEmpty();SaveHistory();PopulateHistory();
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
