using Avalonia;
using Taiye.AI;
using Taiye.Storage;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

public sealed partial class MainWindow
{
    private void Settings()=>SettingsTab("GeneralTab");
    private void Settings(bool showModel)=>SettingsTab(showModel?"ModelTab":"GeneralTab");
    private void SettingsTab(string initialTab)
    {
        var originalAppearance=Palette.Current;
        onDismiss=()=>Palette.Apply(originalAppearance);
        static TextBlock Hint(string text)
        {
            var hint=Label(text,13,Muted);
            hint.TextWrapping=TextWrapping.Wrap; hint.TextTrimming=TextTrimming.None;
            return hint;
        }
        static Border Rule() => new() { Height=1, Background=Line };
        static ToggleSwitch Toggle(string name, string title, bool enabled)
        {
            var toggle=new ToggleSwitch { Name=name, IsChecked=enabled, OnContent="", OffContent="", MinWidth=0 };
            AutomationProperties.SetName(toggle,title);
            return toggle;
        }
        static Control Option(string title, string description, ToggleSwitch toggle) =>
            Cells("*,Auto","Auto",(Col(6,Label(title,15),Hint(description)),0,0),(toggle,1,0));

        const string cameraTitle="启动时打开摄像头", foldTitle="回答完成后自动收起详情", ttsTitle="优先使用云端语音朗读", saveTitle="本地保存对话和图片", keyTitle="本机加密记住 API 密钥";
        var camera=Toggle("AutoCamera",cameraTitle,autoCamera);
        var fold=Toggle("AutoFold",foldTitle,autoFold);
        var tts=Toggle("CloudTts",ttsTitle,cloudTts);
        var remember=Toggle("Remember",saveTitle,persist);
        remember.IsEnabled=history!=null;
        var saveKey=Toggle("RememberKey",keyTitle,rememberKey);
        saveKey.IsEnabled=credentialStore!=null;
        var general=Col(20,
            Option(cameraTitle,"下次启动时生效。",camera), Rule(),
            Option(foldTitle,"收起后仍可查看模型、用时与思考过程。",fold), Rule(),
            Option(ttsTitle,"开启后优先调用当前服务的 /audio/speech，不支持时自动回落本机语音。",tts));

        var modelPage=new Grid();
        var providers=new Grid { ColumnDefinitions=new ColumnDefinitions("*,*,*,*"), ColumnSpacing=6 };
        var form=new Grid();
        var modelSection=Col(Space.Lg,providers,form);
        var selection=service;
        TextBox url=null!,key=null!,model=null!;
        Connection Draft()
        {
            var address=url.Text?.Trim().TrimEnd('/')??"";
            var token=key.Text?.Trim() is { Length:>0 } value ? value : selection.Key;
            var id=model.Text?.Trim()??"";
            var source=address==selection.Address && token==selection.Key ? selection : new Connection(selection.Provider,address,token);
            if(id==source.Model) return source;
            return source.WithModel(source.Catalog?.FirstOrDefault(m=>m.Id==id)??new ModelInfo(id));
        }
        void OpenProvider(Provider provider)
        {
            selection=provider==service.Provider ? service :
                connections.GetValueOrDefault(provider)??new(provider,provider.Address());
            foreach(Button option in providers.Children)
            {
                bool active=option.Name==provider.ToString();
                option.Background=active?Palette.Action:Subtle;
                ((TextBlock)option.Content!).Foreground=active?Palette.OnAction:Ink;
            }
            var custom=provider==Provider.Compatible;
            url=new TextBox { Name="Endpoint", Text=selection.Address, IsReadOnly=!custom,
                Watermark="https://…/v1", CornerRadius=new(9) };
            key=new TextBox { Name="Secret", PasswordChar='●', CornerRadius=new(9),
                Watermark=selection.Key.Length>0 ? "已配置，留空保留当前密钥" : "输入 API Key" };
            model=new TextBox { Name="ModelId", Text=selection.Model, Watermark="输入模型 ID 或从列表选择", CornerRadius=new(9) };
            AutomationProperties.SetName(url,"服务地址");
            AutomationProperties.SetName(key,"API 密钥");
            AutomationProperties.SetName(model,"模型名称");
            if(custom) url.TextChanged+=(_,_)=>{ if(url.Text?.Trim().TrimEnd('/')!=selection.Address) model.Text=""; };
            model.TextChanged+=(_,_)=>{
                var id=model.Text?.Trim()??"";
                if(id==selection.Model) return;
                selection=selection.WithModel(selection.Catalog?.FirstOrDefault(m=>m.Id==id)??new ModelInfo(id));
            };
            var catalog=ButtonOf(Row(6,Label("模型列表",13,Accent),Icon("down",14,Accent)),()=>
            {
                var source=Draft();
                if(source.Address!=selection.Address && string.IsNullOrWhiteSpace(key.Text))
                {
                    Notify("更换服务地址需要重新输入密钥"); key.Focus(); return;
                }
                void Return()
                {
                    modelPage.Children.Clear();
                    modelPage.Children.Add(modelSection);
                }
                var list=ModelCatalog(source,(info,items)=>{
                    selection=source.WithModel(info) with { Catalog=items };
                    model.Text=info.Id;
                    Return();
                },Return);
                modelPage.Children.Clear();
                modelPage.Children.Add(list);
            },"获取服务提供的模型","FetchModels");
            catalog.Background=Selected; catalog.Height=Space.ControlHeight;
            catalog.Margin=new(Space.Sm,0,0,0);
            var status=Hint("");
            Button verify=null!;
            verify=ButtonOf(Label("测试连接",13,Accent),TestConnection,"使用模型列表接口验证连接","TestConnection");
            verify.Background=Selected;
            verify.Height=Space.ControlHeight;
            void RefreshStatus()
            {
                status.Foreground=Muted;
                status.Text=selection.Catalog is { } items ? $"已获取 {items.Length} 个模型" : "通过模型列表验证地址和密钥";
            }
            RefreshStatus();
            async void TestConnection()
            {
                var source=Draft();
                if(!source.Ready || (source.Address!=selection.Address && string.IsNullOrWhiteSpace(key.Text)))
                {
                    status.Foreground=Palette.Danger;
                    status.Text="请填写服务地址和对应的密钥";
                    return;
                }
                verify.IsEnabled=false;
                status.Text="正在连接…";
                using var pending=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                void Cancel(object? sender,EventArgs e) => pending.Cancel();
                verify.DetachedFromVisualTree+=Cancel;
                try
                {
                    var items=await source.Solver(http).CatalogAsync(pending.Token);
                    if(pending.IsCancellationRequested || source!=Draft()) return;
                    selection=source.WithCatalog(items);
                    status.Text=$"连接成功 · {items.Length} 个模型";
                    status.Foreground=Accent;
                }
                catch(Exception ex) when(IsCatalogError(ex))
                {
                    status.Foreground=Palette.Danger;
                    status.Text="获取模型列表失败，请检查地址和密钥";
                }
                finally
                {
                    verify.DetachedFromVisualTree-=Cancel;
                    verify.IsEnabled=true;
                }
            }
            var fields=Col(15,
                Col(5,Label("服务地址",13,Muted),url),Col(5,Label("API Key",13,Muted),key),
                Col(5,Label("模型",13,Muted),Cells("*,Auto","Auto",(model,0,0),(catalog,1,0))),
                Rule(),
                Cells("*,Auto","Auto",(status,0,0),(verify,1,0)),
                Hint(rememberKey && credentialStore!=null
                    ? (OperatingSystem.IsWindows() ? "密钥使用 Windows DPAPI 加密保存，重启或更新程序后自动记住。拍题请选择支持图片的模型。"
                        : "密钥以仅当前用户可读权限保存在本地，重启或更新程序后自动记住。拍题请选择支持图片的模型。")
                    : "当前未开启记住密钥，仅本次运行有效。拍题请选择支持图片的模型。"));
            url.MinHeight=key.MinHeight=model.MinHeight=Space.ControlHeight;
            url.TextChanged+=(_,_)=>{status.Text="连接未验证"; status.Foreground=Muted;};
            key.TextChanged+=(_,_)=>{status.Text="连接未验证"; status.Foreground=Muted;};
            form.Children.Clear();
            form.Children.Add(fields);
        }
        int providerCol=0;
        foreach(var provider in Enum.GetValues<Provider>())
        {
            var option=ButtonOf(Label(provider.DisplayName(),13),()=>OpenProvider(provider),"",provider.ToString());
            option.Height=Space.ControlHeight;
            option.Padding=new(Space.Sm,0);
            option.HorizontalAlignment=HorizontalAlignment.Stretch;
            Grid.SetColumn(option,providerCol++);
            providers.Children.Add(option);
        }
        OpenProvider(service.Provider);
        modelPage.Children.Add(modelSection);

        void ClearRecords()
        {
            try { history?.Clear(); learningMemory?.Clear(); credentialStore?.Clear(); }
            catch { Notify("无法删除历史文件，请检查权限"); return; }
            chats.Clear(); memorySnapshot=new(); Switch(new()); PopulateHistory(); RefreshControls();
            Notify("已清空历史记录、学习记忆与已保存密钥");
            if (remember.IsChecked==false) { persist=false; SavePreferences(); }
        }
        var clear=ButtonOf(Label("清空记录",14,Palette.Danger),()=>
            Confirm("清空全部记录？","此设备上的所有对话、题目图片与已保存的 API 密钥都将删除。",ClearRecords));
        clear.Background=Palette.DangerFill; clear.Padding=new(14,9);
        var locationHint=Hint("");
        var keyHintBlock=Hint("");
        var folderInput=new TextBox { Name="DataFolderInput", Text=dataFolder??"", Watermark=DataDirectory.DefaultPath(), FontSize=13, CornerRadius=new(8) };
        folderInput.MinHeight=Space.ControlHeight;
        var openFolderBtn=ButtonOf(Label("打开目录",13),()=>{ if(dataFolder!=null) OpenFolderInFileManager(dataFolder); },"在系统文件管理器中打开当前数据目录","OpenDataFolder");
        openFolderBtn.Background=Subtle; openFolderBtn.Padding=new(12,7);
        void RefreshDataStorageUi()
        {
            folderInput.Text=dataFolder??"";
            openFolderBtn.IsEnabled=dataFolder!=null && Directory.Exists(dataFolder);
            remember.IsEnabled=history!=null;
            saveKey.IsEnabled=credentialStore!=null;
            locationHint.Text=dataFolder==null
                ? "当前目录不可用，仅保留在内存中。可在下方选择一个可写目录启用本地持久化。"
                : $"当前保存在 {dataFolder}。关闭保存不会删除已有记录。";
            keyHintBlock.Text=credentialStore==null
                ? "目录不可用，密钥仅本次运行有效。"
                : (OperatingSystem.IsWindows()
                    ? "使用 Windows 当前用户 DPAPI 加密保存，重启或更新程序后自动记住。公共电脑请关闭。"
                    : "以 0600 仅当前用户可读权限保存，重启或更新程序后自动记住。公共电脑请关闭。");
        }
        void CommitFolderChange(string path,bool reset)
        {
            if(SwitchDataFolder(path,reset,out var msg))
            {
                remember.IsChecked=persist;
                saveKey.IsChecked=rememberKey;
                RefreshDataStorageUi();
                Notify(msg);
            }
            else Notify(msg);
        }
        var browseFolderBtn=ButtonOf(Label("浏览…",13),async ()=>
        {
            try
            {
                var picked=await StorageProvider.OpenFolderPickerAsync(new()
                {
                    Title="选择太爷搜题数据存放目录",
                    AllowMultiple=false
                });
                var local=picked.FirstOrDefault()?.Path.LocalPath;
                if(!string.IsNullOrWhiteSpace(local))
                    CommitFolderChange(local,reset:false);
            }
            catch { Notify("无法打开目录选择器，可直接输入完整路径后点击迁移"); }
        },"选择自定义数据存放目录","BrowseDataFolder");
        browseFolderBtn.Background=Subtle; browseFolderBtn.Padding=new(12,7);
        var applyFolderBtn=ButtonOf(Label("迁移至此",13,Palette.OnAction,FontWeight.Medium),()=>CommitFolderChange(folderInput.Text??"",reset:false),"将现有历史、设置、错题本与加密密钥安全迁移到指定目录","ApplyDataFolder");
        applyFolderBtn.Background=Palette.Action; applyFolderBtn.Padding=new(12,7);
        var resetFolderBtn=ButtonOf(Label("恢复默认",13),()=>CommitFolderChange("",reset:true),$"恢复为系统默认目录（{DataDirectory.DefaultPath()}）并迁移数据","ResetDataFolder");
        resetFolderBtn.Background=Subtle; resetFolderBtn.Padding=new(12,7);
        RefreshDataStorageUi();

        var folderSection=Col(10,
            Label("数据存放位置",15),
            Hint($"保存历史对话、偏好设置、学习记忆与加密密钥。默认目录：{DataDirectory.DefaultPath()}。切换时会自动安全复制现有数据，不删除原目录文件。"),
            Cells("*,Auto","Auto",(folderInput,0,0),(browseFolderBtn,1,0)),
            Row(8,applyFolderBtn,openFolderBtn,resetFolderBtn));
        browseFolderBtn.Margin=new(8,0,0,0);

        var data=Col(20,
            folderSection,Rule(),
            Cells("*,Auto","Auto",(Col(3,Label(saveTitle,15),locationHint),0,0),(remember,1,0)),Rule(),
            Cells("*,Auto","Auto",(Col(3,Label(keyTitle,15),keyHintBlock),0,0),(saveKey,1,0)),Rule(),
            Col(10,Label("清空历史对话",15),Hint("删除本机全部对话、题目图片和已保存密钥，无法恢复。公共电脑用完请清空记录。"),clear));
        var about=Col(16,AppArt.Picture("AboutLogo",AppArt.Logo,124).Center(),
            Hint("拍下题目、上传图片或输入问题，在同一段对话中继续追问。"),Rule(),
            Hint("仅在发送时提交题目和对话上下文。请勿上传个人敏感信息。"),
            Hint("AI 生成的解答可能有误，请核对关键步骤。"));

        var wsToggle=Toggle("WebSearchEnabled","开启联网搜索",webSearchEnabled);
        var wsFetch=Toggle("WebSearchFetchPages","自动抓取参考网页正文",webSearchFetchPages);
        var wsModeChoice=webSearchMode==WebSearchMode.Off?WebSearchMode.Auto:webSearchMode;
        var wsEngineChoice=localSearchEngine;
        var wsModeBar=new Grid { ColumnDefinitions=new ColumnDefinitions("*,*,*"), ColumnSpacing=6 };
        var wsModeHint=Hint("");
        void RefreshWsMode()
        {
            foreach(Button b in wsModeBar.Children)
            {
                bool active=b.Name=="WsMode:"+wsModeChoice;
                b.Background=active?Palette.Action:Subtle;
                ((TextBlock)b.Content!).Foreground=active?Palette.OnAction:Ink;
            }
            var nativeName=NativeWebSearch.DescribeProfile(selection.Provider,selection.Address,selection.Model);
            wsModeHint.Text=wsModeChoice switch
            {
                WebSearchMode.Native=>$"直接向对话接口声明服务端内置工具（当前识别：{nativeName}，如 DeepSeek deepseek_web_search + deepseek_read_url、OpenAI、Gemini 等），由服务端自动执行并返回引用。",
                WebSearchMode.Local=>"完全使用本地免 API Key 引擎（SearXNG / Bing / DuckDuckGo / 维基百科），不调用云端官方搜索接口。",
                _=>"推荐：优先使用官方独立搜索与抓页接口（DeepSeek 已完整接入 /v1/tools/search 与 /v1/tools/fetch），在 Agent 多轮思考中按需多次检索与精读网页；其他模型或接口不可用时自动无缝回退免费搜索引擎。"
            };
        }
        var wsModes=new[]
        {
            (WebSearchMode.Auto,"智能（官方搜索优先）"),
            (WebSearchMode.Native,"服务端内置工具"),
            (WebSearchMode.Local,"本地免费搜索")
        };
        for(int i=0;i<wsModes.Length;i++)
        {
            var (m,label)=wsModes[i];
            var btn=ButtonOf(Label(label,13),()=>{ wsModeChoice=m; RefreshWsMode(); },"",$"WsMode:{m}");
            btn.Height=Space.ControlHeight; btn.Padding=new(Space.Sm,0);
            btn.HorizontalAlignment=HorizontalAlignment.Stretch;
            Grid.SetColumn(btn,i);
            wsModeBar.Children.Add(btn);
        }
        var wsEngineBar=new Grid { ColumnDefinitions=new ColumnDefinitions("*,*,*,*"), ColumnSpacing=6 };
        var wsEngineHint=Hint("");
        void RefreshWsEngine()
        {
            foreach(Button b in wsEngineBar.Children)
            {
                bool active=b.Name=="WsEngine:"+wsEngineChoice;
                b.Background=active?Palette.Action:Subtle;
                ((TextBlock)b.Content!).Foreground=active?Palette.OnAction:Ink;
            }
            wsEngineHint.Text=wsEngineChoice switch
            {
                LocalSearchEngine.Bing=>"使用 Bing 必应网页检索，免 API Key，国内网络访问稳定。",
                LocalSearchEngine.DuckDuckGo=>"使用 DuckDuckGo HTML 轻量检索，免 API Key，注重隐私。",
                LocalSearchEngine.Searxng=>"使用你自己的开源 SearXNG 实例（JSON API），无调用配额限制。",
                _=>"自动链路：若配置了 SearXNG 优先使用，否则 Bing 优先，不足时自动回退 DuckDuckGo 与维基百科。"
            };
        }
        var wsEngines=new[]
        {
            (LocalSearchEngine.Auto,"自动（推荐）"),
            (LocalSearchEngine.Bing,"Bing 必应"),
            (LocalSearchEngine.DuckDuckGo,"DuckDuckGo"),
            (LocalSearchEngine.Searxng,"SearXNG")
        };
        for(int i=0;i<wsEngines.Length;i++)
        {
            var (eng,label)=wsEngines[i];
            var btn=ButtonOf(Label(label,13),()=>{ wsEngineChoice=eng; RefreshWsEngine(); },"",$"WsEngine:{eng}");
            btn.Height=Space.ControlHeight; btn.Padding=new(Space.Sm,0);
            btn.HorizontalAlignment=HorizontalAlignment.Stretch;
            Grid.SetColumn(btn,i);
            wsEngineBar.Children.Add(btn);
        }
        var searxInput=new TextBox
        {
            Name="SearxngUrl", Text=searxngUrl,
            Watermark="可选，自托管地址如 http://localhost:8080",
            CornerRadius=new(9), MinHeight=Space.ControlHeight
        };
        AutomationProperties.SetName(searxInput,"SearXNG 实例地址");
        RefreshWsMode();
        RefreshWsEngine();
        var webSearchPage=Col(18,
            Option("默认允许 AI 自主联网","开启后默认赋予模型联网能力，由 AI 自行判断是否检索；如需某次必定联网，可在输入框左下角「+」菜单中点选「强制联网搜索」。",wsToggle), Rule(),
            Col(8,Label("联网策略",15),wsModeBar,wsModeHint), Rule(),
            Col(8,Label("本地免费搜索引擎（免 Key）",15),wsEngineBar,wsEngineHint),
            Col(5,Label("SearXNG 实例地址（可选）",13,Muted),searxInput,
                Hint("开源免费元搜索引擎，填好地址后即可作为高质量本地/局域网搜索源（需开启 SearXNG 的 json 输出格式）。")), Rule(),
            Option("自动抓取参考网页正文","本地搜索后并发提取前 3 篇网页正文，帮助模型获得完整上下文，减少幻觉。",wsFetch));

        var agentToolsToggle=Toggle("AgentToolsEnabled","启用 Agent 多步工具闭环",agentToolsEnabled);
        var mcpApprovalToggle=Toggle("McpRequireApproval","外部 MCP 工具执行前需要审批",mcpRequireApproval);
        var draftServers=mcpServers.ToList();
        var mcpListPanel=Col(Space.Sm);
        var mcpStatus=Hint("");
        var mcpName=new TextBox { Name="McpName", Watermark="名称（如 filesystem / arxiv）", CornerRadius=new(9), MinHeight=36 };
        var mcpTransport="stdio";
        var mcpCmdOrUrl=new TextBox { Name="McpCommand", Watermark="启动命令（如 npx）或 HTTP MCP 地址", CornerRadius=new(9), MinHeight=36 };
        var mcpArgs=new TextBox { Name="McpArgs", Watermark="命令行参数（如 -y @modelcontextprotocol/server-filesystem D:\\笔记）", CornerRadius=new(9), MinHeight=36 };
        Button trStdio=null!, trHttp=null!;
        trStdio=ButtonOf(Label("Stdio 本地命令",12.5),()=>{ mcpTransport="stdio"; SyncMcpForm(); },"","McpTransportStdio");
        trHttp=ButtonOf(Label("HTTP / SSE 远程",12.5),()=>{ mcpTransport="http"; SyncMcpForm(); },"","McpTransportHttp");
        trStdio.Height=trHttp.Height=34;
        void SyncMcpForm()
        {
            trStdio.Background=mcpTransport=="stdio"?Palette.Action:Subtle;
            ((TextBlock)trStdio.Content!).Foreground=mcpTransport=="stdio"?Palette.OnAction:Ink;
            trHttp.Background=mcpTransport=="http"?Palette.Action:Subtle;
            ((TextBlock)trHttp.Content!).Foreground=mcpTransport=="http"?Palette.OnAction:Ink;
            mcpArgs.IsVisible=mcpTransport=="stdio";
            mcpCmdOrUrl.Watermark=mcpTransport=="stdio"?"启动命令（如 npx / uvx / python）":"MCP HTTP 地址（如 http://localhost:3000/mcp）";
        }
        void RenderMcpList()
        {
            mcpListPanel.Children.Clear();
            if(draftServers.Count==0)
            {
                mcpListPanel.Children.Add(Hint("尚未配置外部 MCP Server。你可以在下方添加任意符合 Model Context Protocol 标准的工具服务。"));
                return;
            }
            foreach(var srv in draftServers.ToList())
            {
                var item=srv;
                var info=Col(2,
                    Label(item.Name,14,Ink,FontWeight.Medium),
                    Label(item.Transport=="http"?item.Endpoint:$"{item.Command} {item.Arguments}".Trim(),12,Muted));
                var testBtn=ButtonOf(Label("测试",12.5,Accent),async ()=>{
                    mcpStatus.Foreground=Muted; mcpStatus.Text=$"正在连接 MCP · {item.Name}…";
                    using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(12));
                    var st=await mcpHost.TestServerAsync(item,cts.Token);
                    mcpStatus.Foreground=st.Connected?Accent:Palette.Danger;
                    mcpStatus.Text=st.Connected
                        ? $"连接成功 · {item.Name} 发现 {st.ToolCount} 个工具：{string.Join("、",st.ToolNames.Take(6))}"
                        : $"连接失败 · {item.Name}：{st.Error}";
                },"测试 MCP Server 并拉取工具列表");
                testBtn.Background=Selected; testBtn.Padding=new(10,5);
                var delBtn=IconButton("trash","移除 MCP Server",()=>{ draftServers.Remove(item); RenderMcpList(); },size:15,color:Muted);
                delBtn.Width=delBtn.Height=30;
                var row=Cells("*,Auto,Auto","Auto",(info,0,0),(testBtn,1,0),(delBtn,2,0));
                testBtn.Margin=new(Space.Sm,0,Space.Xs,0);
                var card=Card(row,Space.RadiusSm,Subtle);
                card.Padding=new(Space.Md,Space.Sm);
                mcpListPanel.Children.Add(card);
            }
        }
        var addMcpBtn=ButtonOf(Label("添加 MCP Server",13,Accent,FontWeight.Medium),()=>{
            var n=mcpName.Text?.Trim()??"";
            var c=mcpCmdOrUrl.Text?.Trim()??"";
            if(n.Length==0 || c.Length==0) { mcpStatus.Foreground=Palette.Danger; mcpStatus.Text="请填写 MCP 名称与命令/地址"; return; }
            var cfg=mcpTransport=="http"
                ? new McpServerConfig(n,"http",Endpoint:c,Enabled:true)
                : new McpServerConfig(n,"stdio",Command:c,Arguments:mcpArgs.Text?.Trim()??"",Enabled:true);
            draftServers.Add(cfg);
            mcpName.Text=""; mcpCmdOrUrl.Text=""; mcpArgs.Text="";
            mcpStatus.Foreground=Accent; mcpStatus.Text=$"已添加 {n}，点击「完成」保存后即可被 AI 自动调用";
            RenderMcpList();
        },"","AddMcpServer");
        addMcpBtn.Background=Selected; addMcpBtn.Height=36;
        SyncMcpForm();
        RenderMcpList();
        var mcpPage=Col(16,
            Option("启用 Agent 多步工具闭环","默认以自主 Agent 运行：模型可根据问题复杂度自行规划步骤并串联/并行调用数学验算（AngouriMath）、联网搜索与精读、执行计划、错题本记忆及外部 MCP 工具。",agentToolsToggle), Rule(),
            Option("外部 MCP 工具执行前需要审批","参考 DeepSeek Harness / OpenCode 权限机制：调用外部 MCP 工具时在流中暂停并弹出「允许本次 / 本会话始终允许 / 拒绝」审批卡。",mcpApprovalToggle), Rule(),
            Col(8,Label("已配置的 MCP 服务器",15),mcpListPanel,mcpStatus), Rule(),
            Col(8,Label("新增 MCP Server（Model Context Protocol）",14.5),
                Row(Space.Sm,trStdio,trHttp), mcpName, mcpCmdOrUrl, mcpArgs, addMcpBtn));

        var title=Label("",20,Ink,FontWeight.SemiBold);
        var body=new ScrollViewer { Margin=new(0,Space.Lg,0,Space.Lg) };
        var nav=Col(Space.Xs);
        Action Tab(string id, string name, string icon, Control page)
        {
            void Open()
            {
                title.Text=name; body.Content=page; body.Offset=Vector.Zero;
                foreach (Button item in nav.Children)
                    item.Background=item.Name==id ? Selected : Brushes.Transparent;
                if(id=="WebSearchTab") RefreshWsMode();
            }
            var tab=ButtonOf(Row(Space.Md-1,Icon(icon,18),Label(name,14.5)),Open,"",id);
            tab.HorizontalAlignment=HorizontalAlignment.Stretch;
            tab.HorizontalContentAlignment=HorizontalAlignment.Left;
            tab.Height=Space.ControlHeight;
            tab.Padding=new(Space.Md,0);
            nav.Children.Add(tab);
            return Open;
        }
        var openGeneral=Tab("GeneralTab","通用","settings",general);
        Tab("AppearanceTab","外观","palette",AppearancePage());
        var openModel=Tab("ModelTab","模型与服务","orbit",modelPage);
        var openWebSearch=Tab("WebSearchTab","联网搜索","globe",webSearchPage);
        var openMcp=Tab("McpTab","工具与 MCP","plug",mcpPage);
        Tab("DataTab","数据管理","steps",data);
        Tab("ContributorsTab","贡献者","users",ContributorsPage());
        Tab("AboutTab","关于","hint",about);
        if(initialTab=="ModelTab") openModel();
        else if(initialTab=="WebSearchTab") openWebSearch();
        else if(initialTab=="McpTab") openMcp();
        else openGeneral();

        void Apply()
        {
            var next=Draft();
            bool changedService=next.Provider!=service.Provider || next.Address!=service.Address;
            if (next.Address.Length!=0 && (!Uri.TryCreate(next.Address,UriKind.Absolute,out var uri) || uri.Scheme!="https" ||
                uri.UserInfo.Length!=0 || uri.Query.Length!=0 || uri.Fragment.Length!=0))
            {
                openModel(); url.Focus(); Notify("请输入有效的 HTTPS 服务地址"); return;
            }
            if (next.Address!=selection.Address && next.Address!="" && string.IsNullOrWhiteSpace(key.Text))
            {
                openModel(); key.Focus(); Notify("更换服务地址需要重新输入密钥"); return;
            }
            if (next.Address=="") next=next with {Key="", Model="", Choice=null, Details=null, Catalog=null};
            if (next.Key.Length>0 && next.Key.Any(c=>c<33 || c>126))
            {
                openModel(); key.Focus(); Notify("请检查 API Key"); return;
            }
            var rawSearx=searxInput.Text?.Trim()??"";
            string normalizedSearx="";
            if (rawSearx.Length>0 && !LocalWebSearch.TryValidateSearxngBase(rawSearx,out normalizedSearx))
            {
                openWebSearch(); searxInput.Focus(); Notify("SearXNG 地址格式无效，请填写 http:// 或 https:// 地址"); return;
            }
            if (wsToggle.IsChecked==true && wsModeChoice==WebSearchMode.Local && wsEngineChoice==LocalSearchEngine.Searxng && normalizedSearx.Length==0)
            {
                openWebSearch(); searxInput.Focus(); Notify("选择 SearXNG 引擎时请填写实例地址"); return;
            }
            onDismiss=null;
            autoCamera=camera.IsChecked==true;
            autoFold=fold.IsChecked==true;
            cloudTts=tts.IsChecked==true;
            webSearchEnabled=wsToggle.IsChecked==true;
            webSearchMode=wsModeChoice;
            localSearchEngine=wsEngineChoice;
            searxngUrl=normalizedSearx;
            webSearchFetchPages=wsFetch.IsChecked==true;
            agentToolsEnabled=agentToolsToggle.IsChecked==true;
            mcpRequireApproval=mcpApprovalToggle.IsChecked==true;
            mcpServers.Clear();
            mcpServers.AddRange(draftServers);
            rememberKey=credentialStore!=null && saveKey.IsChecked==true;
            if(!string.IsNullOrWhiteSpace(key.Text)) presetKey=null;
            bool save=remember.IsChecked==true;
            if (persist!=save)
            {
                persist=save; chats.Clear(); Switch(new());
                if (persist && history!=null) try { chats.AddRange(history.Load()); } catch { Notify("读取历史失败"); }
                PopulateHistory();
            }
            else if(changedService && (current.Messages.Count!=0 || request!=null)) Switch(new());
            SelectService(next); Dismiss();
            DiscoverCapabilities();
        }

        var caption=Muted;
        var credit=Col(4,Label("设计 · 云里是个太阳",12,caption));
        credit.Margin=new(Space.Md,0,0,0);
        var heading=Label("设置",20,Ink,FontWeight.SemiBold);
        var headingRow=new Border { Height=36, Child=heading, Margin=new(Space.Md,0,0,Space.Lg) };
        var side=Card(Cells("*","Auto,*,Auto",(headingRow,0,0),(nav,0,1),(credit,0,2)),0,Palette.Sidebar);
        side.CornerRadius=new(22,0,0,22); side.Padding=new(Space.Md+2,Space.Xl+2,Space.Md+2,Space.Xl);
        side.BorderBrush=Line; side.BorderThickness=new(0,0,1,0);
        var top=Cells("*,Auto","36",(title,0,0),(IconButton("close","关闭",Dismiss),1,0));
        var cancelBtn=ButtonOf(Label("取消"),Dismiss);
        cancelBtn.Height=Space.ControlHeight; cancelBtn.Padding=new(Space.Lg,0);
        var applyBtn=Primary("完成",Apply,"Apply");
        applyBtn.Height=Space.ControlHeight; applyBtn.Padding=new(Space.Xl,0);
        var buttons=Row(Space.Md,cancelBtn,applyBtn);
        buttons.HorizontalAlignment=HorizontalAlignment.Right;
        var panel=Cells("*","Auto,*,Auto",(top,0,0),(body,0,1),(buttons,0,2));
        panel.Margin=new(Space.Xxl+4,Space.Xl+2,Space.Xxl,Space.Xl);
        var card=Card(Cells("176,*","*",(side,0,0),(panel,1,0)),22,Surface,"0 15 48 0 #28000000");
        card.MaxWidth=736; card.MaxHeight=588; card.Margin=new(Space.Xl);
        ShowOverlay(card);
    }
}
