using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

public sealed partial class MainWindow
{
    private void Settings()=>Settings(false);
    private void Settings(bool showModel)
    {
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

        const string cameraTitle="启动时打开摄像头", foldTitle="回答完成后自动收起详情", saveTitle="本地保存对话和图片";
        var camera=Toggle("AutoCamera",cameraTitle,autoCamera);
        var fold=Toggle("AutoFold",foldTitle,autoFold);
        var remember=Toggle("Remember",saveTitle,persist);
        remember.IsEnabled=history!=null;
        var general=Col(22,
            Option(cameraTitle,"下次启动时生效。",camera), Rule(),
            Option(foldTitle,"收起后仍可查看模型、用时等信息。",fold));

        var url=new TextBox { Name="Endpoint", Text=endpoint, Watermark="填写 HTTPS 服务基础地址", CornerRadius=new(9) };
        var key=new TextBox { Name="Secret", PasswordChar='●', CornerRadius=new(9),
            Watermark=secret.Length>0 ? "●●●●●●●●  已预设，留空不更改" : "输入 API Key" };
        AutomationProperties.SetName(url,"服务地址");
        AutomationProperties.SetName(key,"API 密钥");
        int selected=Math.Clamp(effort,0,3);
        var level=Label(Levels[selected],14,Blue,FontWeight.Medium); level.Name="EffortValue";level.Margin=new(0,0,12,0);
        var slider=EffortSlider(selected, i=>{selected=i; level.Text=Levels[i];});
        var parameter=Toggle("SendEffort","发送思考强度参数",sendEffort);
        void UpdateParameter()
        {
            slider.IsEnabled=parameter.IsChecked==true;
            level.Text=slider.IsEnabled?Levels[selected]:"默认";
        }
        UpdateParameter();
        parameter.IsCheckedChanged+=(_,_)=>UpdateParameter();
        var modelPage=Col(11,
            Cells("Auto,*","Auto",(Label("当前模型"),0,0),
                (new TextBlock { Text=ModelName(model), TextAlignment=TextAlignment.Right, TextTrimming=TextTrimming.CharacterEllipsis },1,0)),
            Rule(), Col(6,Cells("*,Auto,Auto","Auto",(Label("思考强度"),0,0),(level,1,0),(parameter,2,0)),slider,
                Hint("模型不支持时可关闭此开关，不发送强度参数。")),
            Rule(), Col(7,Label("服务地址"),url),Col(7,Label("API 密钥"),key),
            Hint("手动修改仅本次有效。更换地址需重填密钥，并开启新对话。"));

        void ClearRecords()
        {
            try { history?.Clear(); }
            catch { Notify("无法删除历史文件，请检查权限"); return; }
            chats.Clear(); Switch(new()); PopulateHistory(); RefreshControls();
            Notify("已清空历史记录");
            if (remember.IsChecked==false) { persist=false; SavePreferences(); }
        }
        var clear=ButtonOf(Label("清空记录",14,Brush("#CB3636")),()=>
            Confirm("清空全部记录？","此设备上的所有对话和题目图片都将删除。",ClearRecords));
        clear.Background=Brush("#FFF1F1"); clear.Padding=new(14,9);
        string location=history==null?"目录不可用，仅保留在内存中。":
            OperatingSystem.IsWindows()?@"保存在 D:\太爷。关闭保存不会删除已有记录。":
            "保存在系统临时目录，可能被系统清理。关闭保存不会删除已有记录。";
        var data=Col(22,Option(saveTitle,location,remember),Rule(),
            Col(10,Label("清空历史对话",15),Hint("删除本机全部对话和题目图片，无法恢复。公共电脑用完请清空记录。"),clear));
        var about=Col(16,AppArt.Picture("AboutLogo",AppArt.Logo,124).Center(),
            Hint("拍下题目、上传图片或输入问题，在同一段对话中继续追问。"),Rule(),
            Hint("仅在发送时提交题目和对话上下文。请勿上传个人敏感信息。"),
            Hint("AI 生成的解答可能有误，请核对关键步骤。"));

        var title=Label("",19,Ink,FontWeight.SemiBold);
        var body=new ScrollViewer { Margin=new(0,22,0,18) };
        var nav=Col(5);
        Action Tab(string id, string name, string icon, Control page)
        {
            void Open()
            {
                title.Text=name; body.Content=page; body.Offset=Vector.Zero;
                foreach (Button item in nav.Children)
                    item.Background=item.Name==id ? Brush("#E4EAF2") : Brushes.Transparent;
            }
            var tab=ButtonOf(Row(11,Icon(icon,18),Label(name,15)),Open,"",id);
            tab.HorizontalAlignment=HorizontalAlignment.Stretch;
            tab.HorizontalContentAlignment=HorizontalAlignment.Left; tab.Padding=new(13,12);
            nav.Children.Add(tab);
            return Open;
        }
        var openGeneral=Tab("GeneralTab","通用","settings",general);
        var openModel=Tab("ModelTab","模型","quick",modelPage);
        Tab("DataTab","数据管理","steps",data);
        Tab("AboutTab","关于","hint",about);
        if(showModel) openModel();else openGeneral();

        void Apply()
        {
            string next=url.Text?.Trim().TrimEnd('/')??"", token=key.Text?.Trim()??"";
            if (next.Length!=0 && (!Uri.TryCreate(next,UriKind.Absolute,out var uri) || uri.Scheme!="https" ||
                uri.UserInfo.Length!=0 || uri.Query.Length!=0 || uri.Fragment.Length!=0))
            {
                openModel(); url.Focus(); Notify("请输入有效的 HTTPS 服务地址"); return;
            }
            if (next!=endpoint.TrimEnd('/') && next!="" && token=="")
            {
                openModel(); key.Focus(); Notify("更换服务地址需要重新输入密钥"); return;
            }
            bool changedService=next!=endpoint.TrimEnd('/') && (current.Messages.Count!=0 || request!=null);
            if (next=="") secret=""; else if (token!="") secret=token;
            endpoint=next; loadedModels=false; autoCamera=camera.IsChecked==true;
            autoFold=fold.IsChecked==true; effort=selected;sendEffort=parameter.IsChecked==true;
            bool save=remember.IsChecked==true;
            if (persist!=save)
            {
                persist=save; chats.Clear(); Switch(new());
                if (persist && history!=null) try { chats.AddRange(history.Load()); } catch { Notify("读取历史失败"); }
                PopulateHistory();
            }
            else if(changedService) Switch(new());
            SavePreferences(); RefreshControls(); Dismiss();
        }

        var caption=Brush("#9399A4");
        var credit=Col(4,Label("Power BY GPT6.3Astra",12,caption),Label("Design by 云里是个太阳",12,caption));
        credit.Margin=new(8,0);
        var heading=Label("设置",21,Ink,FontWeight.SemiBold); heading.Margin=new(10,0,0,24);
        var side=Card(Cells("*","Auto,*,Auto",(heading,0,0),(nav,0,1),(credit,0,2)),0,Brush("#F6F7F9"));
        side.CornerRadius=new(22,0,0,22); side.Padding=new(14,25,14,22);
        var top=Cells("*,Auto","Auto",(title,0,0),(IconButton("close","关闭",Dismiss),1,0));
        var buttons=Row(12,ButtonOf(Label("取消"),Dismiss),Primary("完成",Apply,"Apply"));
        buttons.HorizontalAlignment=HorizontalAlignment.Right;
        var panel=Cells("*","Auto,*,Auto",(top,0,0),(body,0,1),(buttons,0,2));
        panel.Margin=new(28,20,24,22);
        var card=Card(Cells("188,*","*",(side,0,0),(panel,1,0)),22,White,"0 12 60 0 #260A101F");
        card.MaxWidth=680; card.MaxHeight=550; card.Margin=new(20);
        ShowOverlay(card);
    }
}
