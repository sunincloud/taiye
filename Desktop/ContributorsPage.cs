using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

public sealed partial class MainWindow
{
    private sealed record Contributor(string Initials, string Name, string Handle, string Role, string Summary);

    private static readonly Contributor[] ProjectContributors =
    [
        new("云", "云里是个太阳", "@sunincloud", "发起人 · 视觉与客户端",
            "负责太爷搜题品牌视觉设计、桌面端初始架构、拍照搜题流程与核心交互体验。"),
        new("MC", "MCHuoRan", "@MCHuoRan", "核心贡献者 · 功能与优化",
            "负责历史记录保护与草稿恢复、多服务模型与推理控制器、主题外观、思考过程展示与公式排版优化。")
    ];

    private static Control ContributorsPage()
    {
        static TextBlock Wrap(string text, double size, IBrush color)
        {
            var block = Label(text, size, color);
            block.TextWrapping = TextWrapping.Wrap;
            block.TextTrimming = TextTrimming.None;
            block.LineHeight = 20;
            return block;
        }

        var cards = Col(Space.Md);
        foreach (var person in ProjectContributors)
        {
            var avatarText = Label(person.Initials, person.Initials.Length > 1 ? 15 : 18, Accent, FontWeight.Bold).Center();
            var avatar = Card(avatarText, 22, Selected);
            avatar.Width = avatar.Height = 44;
            avatar.VerticalAlignment = VerticalAlignment.Top;
            avatar.Margin = new(0, 2, Space.Md + 2, 0);

            var badgeText = Label(person.Role, 12, Accent, FontWeight.Medium);
            var badge = Card(badgeText, Space.Sm, Selected);
            badge.Padding = new(Space.Sm, 3);
            badge.VerticalAlignment = VerticalAlignment.Center;

            var nameRow = Row(Space.Sm,
                Label(person.Name, 16, Ink, FontWeight.SemiBold),
                badge);
            var handle = Label(person.Handle, 12.5, Muted);
            var summary = Wrap(person.Summary, 13, Muted);
            summary.Margin = new(0, 4, 0, 0);

            var info = Col(2, nameRow, handle, summary);
            var row = Cells("Auto,*", "Auto", (avatar, 0, 0), (info, 1, 0));
            var card = Card(row, Space.RadiusMd + 2, Subtle);
            card.Padding = new(Space.Lg, Space.Md + 2);
            card.BorderBrush = Line;
            card.BorderThickness = new(1);
            cards.Children.Add(card);
        }

        var intro = Wrap("感谢以下两位贡献者共同构建并持续完善太爷搜题。", 13.5, Muted);
        var repo = Wrap("项目仓库：github.com/sunincloud/taiye-logo", 12.5, Muted);
        var stack = Wrap("开源致谢：Avalonia、SkiaSharp、CSharpMath、Svg.Skia、ScottPlot、FlashCap、Magic UI Particles、Motion（详见 THIRD_PARTY_NOTICES.md）。", 12.5, Muted);
        return Col(Space.Lg, intro, cards, new Border { Height = 1, Background = Line }, Col(6, repo, stack));
    }
}
