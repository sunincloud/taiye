using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Taiye.AI;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

public sealed partial class MainWindow
{
    private sealed record Connection(Provider Provider, string Address, string Key="", string Model="",
        ModelInfo? Details=null, ReasoningSelection? Choice=null, ModelInfo[]? Catalog=null)
    {
        public bool Ready => Address.Length>0 && Key.Length>0;
        public Solver Solver(HttpClient http) => new(http, Address, Key, Provider);
        public ReasoningProfile Profile => Details?.Profile ?? ReasoningProfile.Unknown;
        public ReasoningSelection Selection => Profile.Validate(Choice);

        public Connection WithModel(ModelInfo info)
        {
            if (Model==info.Id && Profile.HasOptions && info.Profile.Supported==null && !info.Profile.HasOptions)
                return this;
            var choice = Model==info.Id ? info.Profile.Validate(Choice) : new ReasoningSelection();
            return this with {Model=info.Id, Details=info, Choice=choice};
        }

        public Connection WithCatalog(ModelInfo[] catalog)
        {
            var current = catalog.FirstOrDefault(m=>m.Id==Model);
            return (current==null ? this : WithModel(current)) with { Catalog=catalog };
        }
    }

    private readonly Dictionary<Provider,Connection> connections = new();
    private Connection service = new(Provider.Compatible, "");
    private CancellationTokenSource? discovery;

    private void SelectService(Connection next)
    {
        if (next.Key!=service.Key || next.Address!=service.Address || next.Provider!=service.Provider || next.Model!=service.Model)
            discovery?.Cancel();
        connections[service.Provider]=service;
        service=next;
        RefreshControls();
        SavePreferences();
    }

    private static string Level(Connection value) => value.Profile.Describe(value.Selection);

    private void ChooseModel()
    {
        if(!service.Ready) { Settings(true); return; }
        if(service.Model.Length==0) { ChooseFromCatalog(); return; }

        var profile=service.Profile;
        var state=Label(Level(service),17,profile.HasOptions?Accent:Ink,FontWeight.SemiBold).Center();
        state.MaxWidth=206;
        state.Name="EffortValue";
        EffortTrack? track=null;
        Button? modeButton=null;
        var reset=IconButton("retry","恢复默认推理配置",()=>Reset(),"ResetEffort",size:17);
        reset.HorizontalAlignment=HorizontalAlignment.Right;
        reset.IsVisible=profile.HasOptions;
        var header=Cells("34,*,34","Auto",(state,1,0),(reset,2,0));
        var name=Label(service.Model,14,Muted);
        name.MaxWidth=236;
        var rightChevron=Icon("right",14,Muted); rightChevron.Margin=new(0,1,0,0);
        var choose=ButtonOf(Row(5,name,rightChevron),ChooseFromCatalog,service.Model,"ChooseModel").Center();
        choose.Padding=new(10,6);
        var panel=Col(0,header,choose);
        panel.Width=282;
        panel.Name="ModelController";
        void Preview(ReasoningSelection value,bool high)
        {
            state.Text=profile.Describe(value);
            state.Foreground=high ? Palette.Intense : profile.HasOptions ? Accent : Ink;
        }
        void Commit(ReasoningSelection value)
        {
            var choice=profile.Validate(value);
            if(service.Selection!=choice) SelectService(service with {Choice=choice});
        }
        void Reset()
        {
            var value=new ReasoningSelection();
            Commit(value);
            if(track!=null) track.Reset(value);
            else Preview(value,false);
            UpdateMode();
        }
        if(profile.Budget!=null || profile.Levels.Length>0)
        {
            track=new EffortTrack(profile,service.Selection,Preview,Commit);
            panel.Children.Add(track);
        }
        void UpdateMode()
        {
            if(modeButton==null) return;
            var current=profile.Modes.FirstOrDefault(m=>m.Id==service.Selection.Mode)?.Label ?? "默认模式";
            var downChevron=Icon("down",14,Muted); downChevron.Margin=new(0,1,0,0);
            modeButton.Content=Row(6,Label(current,13,Muted),downChevron);
        }
        if(profile.Modes.Length>0)
        {
            modeButton=ButtonOf(Label(""),ChooseRunMode,"切换运行模式","RunMode").Center();
            UpdateMode();
            panel.Children.Add(modeButton);
        }
        ShowMenu(models,panel,PlacementMode.TopEdgeAlignedRight,12);
    }

    private void ChooseRunMode()
    {
        var panel=Col(2);
        panel.Width=190;
        void Pick(string? id)
        {
            SelectService(service with { Choice=service.Profile.Validate(service.Selection with { Mode=id }) });
            ChooseModel();
        }
        panel.Children.Add(MenuRow("默认",()=>Pick(null),selected:service.Selection.Mode==null));
        foreach(var mode in service.Profile.Modes)
            panel.Children.Add(MenuRow(mode.Label,()=>Pick(mode.Id),selected:service.Selection.Mode==mode.Id,id:"RunMode:"+mode.Id));
        ShowMenu(models,panel,PlacementMode.TopEdgeAlignedRight);
    }

    private async void ChooseFromCatalog()
    {
        var body=Col(2);
        body.Width=286;
        var scroll=new ScrollViewer {Content=body, MaxHeight=Math.Clamp(Bounds.Height-128,170,356),
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        void Choose(ModelInfo info)
        {
            SelectService(service.WithModel(info));
            ChooseModel();
            DiscoverCapabilities();
        }
        void Render()
        {
            body.Children.Clear();
            var items=service.Catalog ?? [];
            if(service.Model.Length>0 && !items.Any(m=>m.Id==service.Model))
                items=[service.Details??new ModelInfo(service.Model),..items];
            foreach(var info in items)
                body.Children.Add(MenuRow(info.Id,()=>Choose(info),selected:info.Id==service.Model,id:"Model:"+info.Id));
            if(items.Length==0) body.Children.Add(Label("暂无可用模型",14,Muted).Center());
        }
        if(service.Catalog==null) body.Children.Add(Label("正在获取模型…",14,Muted).Center());
        else Render();
        var menu=ShowMenu(models,scroll,PlacementMode.TopEdgeAlignedRight);
        if(service.Catalog!=null) return;
        var original=service;
        using var pending=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        void Cancel(object? sender,EventArgs e) => pending.Cancel();
        menu.Closed+=Cancel;
        try
        {
            var result=await original.Solver(http).CatalogAsync(pending.Token);
            if(service!=original || !menu.IsOpen) return;
            SelectService(service.WithCatalog(result));
            Render();
        }
        catch (Exception ex) when (IsCatalogError(ex))
        {
            if(menu.IsOpen && service==original)
            {
                body.Children.Clear();
                if(service.Model.Length>0)
                    body.Children.Add(MenuRow(service.Model,()=>ChooseModel(),selected:true));
                else body.Children.Add(Label("无法获取模型列表",14,Muted).Center());
            }
        }
        finally { menu.Closed-=Cancel; }
    }

    private static bool IsCatalogError(Exception ex) =>
        ex is HttpRequestException or IOException or InvalidDataException or ArgumentException or OperationCanceledException;

    private async void DiscoverCapabilities()
    {
        var source=service;
        if(!source.Ready || source.Model.Length==0 || source.Profile.HasOptions || source.Profile.Supported==false) return;
        discovery?.Cancel();
        using var pending=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        discovery=pending;
        try
        {
            var solver=source.Solver(http);
            var resolved=source;
            if(source.Catalog==null)
            {
                try { resolved=source.WithCatalog(await solver.CatalogAsync(pending.Token)); }
                catch(Exception ex) when(IsCatalogError(ex) && !pending.IsCancellationRequested) { }
                if(service!=source || pending.IsCancellationRequested) return;
            }
            if(!resolved.Profile.HasOptions && resolved.Profile.Supported!=false)
            {
                var details=await solver.DescribeAsync(resolved.Details??new ModelInfo(source.Model),pending.Token);
                if(service!=source || pending.IsCancellationRequested) return;
                var list=resolved.Catalog?.Select(m=>m.Id==details.Id?details:m).ToArray();
                resolved=resolved.WithModel(details) with {Catalog=list};
            }
            if(resolved==source) return;
            SelectService(resolved);
            if(activeFlyout?.Content is Border {Child:StackPanel panel} && panel.Name=="ModelController") ChooseModel();
        }
        catch(Exception ex) when(IsCatalogError(ex)) { /* No metadata: keep the service default. */ }
        finally { if(discovery==pending) discovery=null; }
    }

    private Control ModelCatalog(Connection source, Action<ModelInfo,ModelInfo[]?> select, Action back)
    {
        var input=new TextBox { Name="ModelSearch",Watermark="搜索或输入完整模型 ID",CornerRadius=new(10) };
        var rows=Col(2);
        var scroll=new ScrollViewer {Content=rows,MaxHeight=245,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var status=Label("",13,Muted);
        status.TextWrapping=TextWrapping.Wrap;
        var items=source.Catalog;
        bool loading=false,failed=false;
        var panel=Col(10);
        CancellationTokenSource? pending=null;
        var use=Primary("使用",Use,"UseModel");
        Button reload=null!;
        reload=IconButton("retry","刷新模型列表",Fetch,"RefreshModels");
        void Use()
        {
            var id=input.Text?.Trim()??"";
            if(id.Length>0) select(items?.FirstOrDefault(m=>m.Id==id)??new ModelInfo(id),items);
        }
        use.Margin=new(8,0,0,0);
        panel.Children.Add(Cells("Auto,*,Auto","Auto",
            (IconButton("back","返回",back,"ModelBack"),0,0),(Label("模型列表",15,Ink,FontWeight.SemiBold),1,0),(reload,2,0)));
        panel.Children.Add(Cells("*,Auto","Auto",(input,0,0),(use,1,0)));
        panel.Children.Add(status);
        panel.Children.Add(scroll);

        void Render()
        {
            var query=input.Text?.Trim()??"";
            use.IsEnabled=query.Length>0;
            rows.Children.Clear();
            foreach(var info in items??[])
                if(info.Id.Contains(query,StringComparison.OrdinalIgnoreCase))
                    rows.Children.Add(MenuRow(info.Id,()=>select(info,items!),selected:info.Id==source.Model,id:"Model:"+info.Id));
            status.Text=loading?"正在获取模型…":!source.Ready?"请先填写服务地址和密钥，或手动输入模型 ID。":
                failed?"获取失败，请检查连接或手动输入模型 ID。":
                rows.Children.Count==0?"没有匹配的模型，可直接使用输入的 ID。":"";
            status.IsVisible=status.Text.Length>0;
            reload.IsEnabled=source.Ready && !loading;
        }

        async void Fetch()
        {
            if(!source.Ready || loading) return;
            using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(12));
            pending=cts;
            loading=true;
            failed=false;
            Render();
            try {items=await source.Solver(http).CatalogAsync(cts.Token);}
            catch(Exception ex) when(IsCatalogError(ex)) {failed=true;}
            finally {pending=null;loading=false;Render();}
        }
        panel.DetachedFromVisualTree+=(_,_)=>pending?.Cancel();
        input.TextChanged+=(_,_)=>{scroll.Offset=Vector.Zero;Render();};
        input.KeyDown+=(_,e)=>{ if(e.Key==Avalonia.Input.Key.Enter && use.IsEnabled){e.Handled=true;Use();} };
        Render();
        if(items==null && source.Ready) Fetch();
        return panel;
    }
}
