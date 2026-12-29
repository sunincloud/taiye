using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Taiye.Storage;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

public sealed partial class MainWindow
{
    private void OpenMemoryCenter()
    {
        int activeTab = 0; // 0 = mistakes, 1 = facts
        bool dueOnly = false;
        var listPanel = Col(Space.Sm);
        Button tabMistakes = null!, tabFacts = null!, dueFilter = null!;
        Grid addFactBar = null!;
        tabMistakes = ButtonOf(Label("错题本（SM-2）", 13.5), () => { activeTab = 0; Render(); }, "", "MemoryTabMistakes");
        tabFacts = ButtonOf(Label("学习档案", 13.5), () => { activeTab = 1; Render(); }, "", "MemoryTabFacts");
        tabMistakes.Height = tabFacts.Height = 36;
        dueFilter = ButtonOf(Label("仅看今日待复习", 12.5, Muted), () => { dueOnly = !dueOnly; Render(); }, "", "FilterDueMistakes");
        dueFilter.Height = 32;

        var factCategory = "profile";
        var factInput = new TextBox { Name = "NewMemoryFact", Watermark = "手动添加长期学习记忆，如：高二理科，目标冲刺清北数学…", CornerRadius = new(9), MinHeight = 36 };
        var addFactBtn = Primary("添加", () =>
        {
            var txt = factInput.Text?.Trim() ?? "";
            if (txt.Length == 0) return;
            LearningMemory.AddOrUpdateFact(memorySnapshot, factCategory, txt);
            SaveMemory();
            factInput.Text = "";
            Render();
            Notify("已保存到学习档案");
        }, "AddMemoryFact");
        addFactBtn.Height = 36;
        addFactBtn.Margin = new(Space.Sm, 0, 0, 0);
        addFactBar = Cells("*,Auto", "Auto", (factInput, 0, 0), (addFactBtn, 1, 0));

        void Render()
        {
            int dueCount = memorySnapshot.Mistakes.Count(m => m.IsDue());
            tabMistakes.Background = activeTab == 0 ? Selected : Brushes.Transparent;
            ((TextBlock)tabMistakes.Content!).Foreground = activeTab == 0 ? Accent : Ink;
            ((TextBlock)tabMistakes.Content!).Text = dueCount > 0 ? $"错题本 · {dueCount} 待复习" : $"错题本（{memorySnapshot.Mistakes.Count}）";

            tabFacts.Background = activeTab == 1 ? Selected : Brushes.Transparent;
            ((TextBlock)tabFacts.Content!).Foreground = activeTab == 1 ? Accent : Ink;
            ((TextBlock)tabFacts.Content!).Text = $"学习档案（{memorySnapshot.Facts.Count}）";

            dueFilter.IsVisible = activeTab == 0;
            dueFilter.Background = dueOnly ? Selected : Subtle;
            ((TextBlock)dueFilter.Content!).Foreground = dueOnly ? Accent : Muted;
            addFactBar.IsVisible = activeTab == 1;

            listPanel.Children.Clear();
            if (activeTab == 0)
            {
                var items = dueOnly
                    ? memorySnapshot.Mistakes.Where(m => m.IsDue()).ToList()
                    : memorySnapshot.Mistakes.ToList();
                if (items.Count == 0)
                {
                    var empty = Label(dueOnly ? "今日暂无待复习错题，做得不错！" : "还没有错题记录。点击回答下方的「收藏错题」，或在辅导中由 AI 自动归档。", 13.5, Muted);
                    empty.TextWrapping = TextWrapping.Wrap;
                    empty.Margin = new(Space.Sm, Space.Xl);
                    listPanel.Children.Add(empty);
                    return;
                }
                foreach (var m in items)
                {
                    var item = m;
                    bool due = item.IsDue();
                    var badge = Card(Label(due ? "待复习" : $"间隔 {item.IntervalDays} 天 · {item.NextReviewAt:MM-dd}", 11.5, due ? Palette.Warning : Accent, FontWeight.Medium), 6, due ? Palette.Subtle : Selected);
                    badge.Padding = new(8, 3);
                    var header = Cells("*,Auto", "Auto",
                        (Label($"{item.Subject} · {item.Topic}", 14, Ink, FontWeight.SemiBold), 0, 0),
                        (badge, 1, 0));
                    var qText = Label(item.Question, 13.5, Ink); qText.TextWrapping = TextWrapping.Wrap; qText.MaxLines = 3;
                    var causeText = Label($"易错根因：{item.RootCause}", 12.5, Muted); causeText.TextWrapping = TextWrapping.Wrap;
                    var tipText = Label($"防错要点：{item.Takeaway}", 12.5, Muted); tipText.TextWrapping = TextWrapping.Wrap;

                    var practiceBtn = ButtonOf(Label("立即复练", 12.5, Accent, FontWeight.Medium), () =>
                    {
                        Dismiss();
                        RevealChat();
                        input.Text = $"请针对我错题本中的【{item.Subject} · {item.Topic}】设计 1 道变式巩固题，并重点检验这个易错点：{item.RootCause}\n原题参考：{item.Question}";
                        Submit();
                    }, "让 AI 生成变式巩固题");
                    practiceBtn.Background = Selected; practiceBtn.Padding = new(10, 5);

                    Button ReviewBtn(string text, int quality)
                    {
                        var b = ButtonOf(Label(text, 12.5, Muted), () =>
                        {
                            item.RecordReview(quality);
                            SaveMemory();
                            Render();
                            Notify($"已更新 SM-2 复习计划（下次：{item.NextReviewAt:MM-dd}）");
                        });
                        b.Background = Subtle; b.Padding = new(9, 5);
                        return b;
                    }
                    var delBtn = IconButton("trash", "删除错题", () =>
                    {
                        memorySnapshot.Mistakes.Remove(item);
                        SaveMemory();
                        Render();
                    }, size: 15, color: Muted);
                    delBtn.Width = delBtn.Height = 30;

                    var actionRow = Cells("*,Auto", "Auto",
                        (Row(6, practiceBtn, ReviewBtn("忘了", 1), ReviewBtn("模糊", 3), ReviewBtn("已掌握", 5)), 0, 0),
                        (delBtn, 1, 0));
                    var body = Col(6, header, qText);
                    if (!string.IsNullOrWhiteSpace(item.RootCause)) body.Children.Add(causeText);
                    if (!string.IsNullOrWhiteSpace(item.Takeaway)) body.Children.Add(tipText);
                    body.Children.Add(actionRow);
                    var card = Card(body, Space.RadiusMd, Surface);
                    card.BorderBrush = Line; card.BorderThickness = new(1);
                    card.Padding = new(Space.Md);
                    listPanel.Children.Add(card);
                }
            }
            else
            {
                if (memorySnapshot.Facts.Count == 0)
                {
                    var empty = Label("暂无长期学习画像。你可以在上方手动添加年级/目标/薄弱学科，或由 AI 在辅导过程中征得信息后自动记录。", 13.5, Muted);
                    empty.TextWrapping = TextWrapping.Wrap;
                    empty.Margin = new(Space.Sm, Space.Xl);
                    listPanel.Children.Add(empty);
                    return;
                }
                foreach (var fact in memorySnapshot.Facts.ToList())
                {
                    var f = fact;
                    var tag = Card(Label(LearningMemory.CategoryLabel(f.Category), 11.5, Accent, FontWeight.Medium), 6, Selected);
                    tag.Padding = new(8, 3);
                    var content = Label(f.Content, 13.5, Ink); content.TextWrapping = TextWrapping.Wrap;
                    var del = IconButton("trash", "删除记忆", () =>
                    {
                        memorySnapshot.Facts.Remove(f);
                        SaveMemory();
                        Render();
                    }, size: 15, color: Muted);
                    del.Width = del.Height = 30;
                    var row = Cells("Auto,*,Auto", "Auto", (tag, 0, 0), (content, 1, 0), (del, 2, 0));
                    content.Margin = new(Space.Sm, 0, Space.Sm, 0);
                    var card = Card(row, Space.RadiusSm, Subtle);
                    card.Padding = new(Space.Md, Space.Sm);
                    listPanel.Children.Add(card);
                }
            }
        }

        Render();
        var top = Cells("*,Auto", "Auto",
            (Row(Space.Sm, Icon("book", 20, Accent), Label("学习记忆与错题本", 18, Ink, FontWeight.SemiBold)), 0, 0),
            (IconButton("close", "关闭", Dismiss), 1, 0));
        var tabs = Cells("*,Auto", "Auto", (Row(Space.Xs, tabMistakes, tabFacts), 0, 0), (dueFilter, 1, 0));
        var scroll = new ScrollViewer { Content = listPanel, MaxHeight = 400 };
        var modal = Card(Col(Space.Md, top, tabs, addFactBar, scroll), 22, Surface, "0 15 48 0 #28000000");
        modal.Name = "MemoryCenterModal";
        modal.Padding = new(Space.Xxl, Space.Xl);
        modal.Width = 660;
        modal.MaxHeight = 590;
        modal.VerticalAlignment = VerticalAlignment.Center;
        ShowOverlay(modal.Center());
    }
}
