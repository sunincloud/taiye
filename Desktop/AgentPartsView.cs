using System.Diagnostics;
using System.Text;
using System.Text.Json;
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

// Faithful Avalonia implementation of DeepSeek Harness's 24px borderless flat DisclosureRow grammar
// combined with OpenCode's Part-Based Agent Ledger:
//   [16px icon / hover chevron]  gap 6  [13px title]  [2px dot]  [13px muted single-line preview / summary]  [duration]
// Expanded content indents 22px directly on the surface (zero nested gray boxes).
// All reasoning, plan, tool calls, and web search rows stay strictly in the Process Region ABOVE the reply.
internal sealed class LiveAgentStreamView : IDisposable
{
    private readonly WidgetHost host;
    private readonly Action<string>? onCopy;
    private readonly StackPanel root = Col(Space.Md - 2);
    private readonly StackPanel processRegion = Col(4); // DSH 4px flow-row gap
    private readonly Border processWrapper;
    private readonly StackPanel contentRegion = Col(Space.Sm);
    private readonly List<StreamingMarkdownView> liveTextViews = [];
    private readonly Dictionary<string, LiveToolRow> toolRowsByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer tickTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Stopwatch shimmerClock = Stopwatch.StartNew();

    private LiveReasoningRow? activeReasoning;
    private StreamingMarkdownView? activeTextView;
    private Border? livePlanCard;
    private bool firstReasoningAssigned;

    public Control View => root;

    public LiveAgentStreamView(WidgetHost host, Action<string>? onCopy)
    {
        this.host = host;
        this.onCopy = onCopy;
        root.Name = "AgentLedger";
        processWrapper = new Border
        {
            Child = processRegion,
            BorderBrush = Line,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            IsVisible = false
        };
        contentRegion.IsVisible = false;
        root.Children.Add(processWrapper);
        root.Children.Add(contentRegion);
        tickTimer.Tick += OnTick;
        tickTimer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        double sweep = (shimmerClock.Elapsed.TotalSeconds % 1.8) / 1.8;
        activeReasoning?.RefreshTimer(sweep);
        foreach (var row in toolRowsByKey.Values)
            if (row.IsRunning) row.RefreshTimer();
    }

    private void ShowProcessRegion()
    {
        processWrapper.IsVisible = true;
        if (contentRegion.IsVisible)
        {
            processWrapper.BorderThickness = new Thickness(0, 0, 0, 1);
            processWrapper.Padding = new Thickness(0, 0, 0, Space.Sm);
        }
    }

    public void AppendReasoning(string chunk)
    {
        if (string.IsNullOrEmpty(chunk)) return;
        CloseActiveText();
        ShowProcessRegion();
        if (activeReasoning == null)
        {
            activeReasoning = new LiveReasoningRow(isFirst: !firstReasoningAssigned);
            firstReasoningAssigned = true;
            processRegion.Children.Add(activeReasoning.View);
        }
        activeReasoning.Append(chunk);
    }

    public void AppendText(string chunk)
    {
        if (string.IsNullOrEmpty(chunk)) return;
        SettleActiveReasoning();
        contentRegion.IsVisible = true;
        if (processWrapper.IsVisible)
        {
            processWrapper.BorderThickness = new Thickness(0, 0, 0, 1);
            processWrapper.Padding = new Thickness(0, 0, 0, Space.Sm);
        }
        if (activeTextView == null)
        {
            activeTextView = new StreamingMarkdownView(host);
            liveTextViews.Add(activeTextView);
            contentRegion.Children.Add(activeTextView.View);
        }
        activeTextView.Append(chunk);
    }

    public void UpdateStep(AgentStepInfo step)
    {
        string key = !string.IsNullOrWhiteSpace(step.CallId) ? step.CallId : $"{step.BatchId}:{step.Tool}";
        // Backfilling an already-mounted server-side native_web_search row in-place must NOT interrupt active reasoning or streaming prose.
        if (step.Tool == "native_web_search" && toolRowsByKey.TryGetValue(key, out var existingNative))
        {
            existingNative.Update(step);
            return;
        }

        if (step.Tool != "native_web_search")
        {
            SettleActiveReasoning();
            CloseActiveText();
        }
        ShowProcessRegion();

        // OpenCode-style live checklist for update_plan
        if (step.Tool.Equals("update_plan", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(step.RawInput))
        {
            var rendered = AgentPartBuilder.TryBuildPlanBlock(step.RawInput);
            if (rendered != null)
            {
                if (livePlanCard == null)
                {
                    livePlanCard = rendered;
                    processRegion.Children.Add(livePlanCard);
                }
                else
                {
                    int idx = processRegion.Children.IndexOf(livePlanCard);
                    if (idx >= 0) processRegion.Children[idx] = rendered;
                    livePlanCard = rendered;
                }
                if (!step.InProgress) return;
            }
        }

        if (toolRowsByKey.TryGetValue(key, out var existing))
        {
            existing.Update(step);
            return;
        }

        var row = new LiveToolRow(step, onCopy);
        toolRowsByKey[key] = row;
        processRegion.Children.Add(row.View);
    }

    public Task<ApprovalDecision> RequestApprovalAsync(AgentApprovalRequest req, CancellationToken ct)
    {
        SettleActiveReasoning();
        CloseActiveText();
        ShowProcessRegion();
        var tcs = new TaskCompletionSource<ApprovalDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reg = ct.Register(() => tcs.TrySetCanceled(ct));

        var card = AgentPartBuilder.BuildApprovalCard(req, decision => tcs.TrySetResult(decision));
        processRegion.Children.Add(card);

        async Task<ApprovalDecision> AwaitAndCleanAsync()
        {
            try { return await tcs.Task; }
            finally { Dispatcher.UIThread.Post(() => processRegion.Children.Remove(card)); }
        }
        return AwaitAndCleanAsync();
    }

    public void Finish()
    {
        SettleActiveReasoning();
        CloseActiveText();
        tickTimer.Stop();
    }

    private void SettleActiveReasoning()
    {
        if (activeReasoning == null) return;
        activeReasoning.Settle();
        activeReasoning = null;
    }

    private void CloseActiveText()
    {
        if (activeTextView == null) return;
        activeTextView.Finish();
        activeTextView = null;
    }

    public void Dispose()
    {
        tickTimer.Stop();
        tickTimer.Tick -= OnTick;
        foreach (var v in liveTextViews) v.Dispose();
    }

    // DSH ReasoningRow: flat 24px borderless disclosure row showing a live single-line preview when collapsed
    // and clean 22px-indented text (no gray card box) when expanded.
    private sealed class LiveReasoningRow
    {
        private readonly Stopwatch sw = Stopwatch.StartNew();
        private readonly StringBuilder buf = new();
        private readonly SelectableTextBlock bodyText = new()
        {
            Foreground = Muted, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 21
        };
        private readonly ScrollViewer scroll;
        private readonly Border bodyContainer;
        private readonly LinearGradientBrush titleShimmer = AgentPartBuilder.CreateTextShimmer();
        private readonly TextBlock titleLabel = Label("思考中", 13, Muted);
        private readonly TextBlock previewLabel = Label("", 12.5, Muted);
        private readonly Border dot = AgentPartBuilder.DotSeparator();
        private readonly ContentControl leadingSlot = new();
        private readonly StackPanel root;
        private bool expanded;
        private bool settled;
        private bool hovered;

        public Control View => root;

        public LiveReasoningRow(bool isFirst)
        {
            titleLabel.Foreground = titleShimmer;
            AgentPartBuilder.UpdateTextShimmer(titleShimmer, 0);
            previewLabel.TextTrimming = TextTrimming.CharacterEllipsis;
            scroll = new ScrollViewer
            {
                Content = bodyText, MaxHeight = 200,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            // Pure DSH indent (22px under title, thin subtle hairline, NO gray card background!)
            var rail = new Border
            {
                Width = 1.5, CornerRadius = new(1), Background = Line,
                Margin = new(7, 3, 13, 3), VerticalAlignment = VerticalAlignment.Stretch
            };
            bodyContainer = new Border
            {
                Child = Cells("Auto,*", "Auto", (rail, 0, 0), (scroll, 1, 0)),
                Padding = new Thickness(0, 4, 0, 6),
                IsVisible = false
            };
            if (isFirst) bodyContainer.Name = "LiveReasoningBody";

            var headerGrid = Cells("Auto,Auto,Auto,*", "Auto",
                (leadingSlot, 0, 0), (titleLabel, 1, 0), (dot, 2, 0), (previewLabel, 3, 0));
            leadingSlot.Width = 16; leadingSlot.Height = 16; leadingSlot.Margin = new(0, 0, 6, 0);

            var trigger = AgentPartBuilder.FlatRowButton(headerGrid, () =>
            {
                expanded = !expanded;
                bodyContainer.IsVisible = expanded;
                previewLabel.IsVisible = dot.IsVisible = !expanded && previewLabel.Text?.Length > 0;
                SyncLeading();
                if (expanded) Dispatcher.UIThread.Post(scroll.ScrollToEnd, DispatcherPriority.Loaded);
            }, "展开或收起思考过程", isFirst ? "ToggleLiveReasoning" : null);
            trigger.PointerEntered += (_, _) => { hovered = true; if (settled) titleLabel.Foreground = Ink; SyncLeading(); };
            trigger.PointerExited += (_, _) => { hovered = false; if (settled) titleLabel.Foreground = Muted; SyncLeading(); };

            SyncLeading();
            root = Col(0, trigger, bodyContainer);
        }

        private void SyncLeading()
        {
            if (expanded)
            {
                var up = Icon("down", 13, hovered ? Ink : Muted);
                up.RenderTransform = new RotateTransform(180);
                leadingSlot.Content = up;
            }
            else if (hovered)
            {
                leadingSlot.Content = Icon("down", 13, Ink);
            }
            else
            {
                leadingSlot.Content = Icon("spark", 13.5, settled ? Muted : Accent);
            }
        }

        public void Append(string chunk)
        {
            buf.Append(chunk);
            var full = buf.ToString().TrimStart();
            bodyText.Text = full;
            var summary = AgentPartBuilder.LatestLinePreview(full);
            previewLabel.Text = summary;
            previewLabel.IsVisible = dot.IsVisible = !expanded && summary.Length > 0;
            if (expanded) Dispatcher.UIThread.Post(scroll.ScrollToEnd, DispatcherPriority.Loaded);
        }

        public void RefreshTimer(double shimmerSweep)
        {
            if (settled) return;
            titleLabel.Text = $"思考中 {sw.Elapsed.TotalSeconds:0.0}s";
            AgentPartBuilder.UpdateTextShimmer(titleShimmer, shimmerSweep);
        }

        public void Settle()
        {
            if (settled) return;
            settled = true;
            sw.Stop();
            titleLabel.Text = sw.ElapsedMilliseconds >= 400 ? $"已思考 {sw.Elapsed.TotalSeconds:0.1}s" : "思考";
            titleLabel.Foreground = hovered ? Ink : Muted;
            var first = AgentPartBuilder.FirstLinePreview(buf.ToString());
            previewLabel.Text = first;
            expanded = false;
            bodyContainer.IsVisible = false;
            previewLabel.IsVisible = dot.IsVisible = first.Length > 0;
            SyncLeading();
        }
    }

    // DSH CommandStatusRow: flat 24px borderless disclosure row for tool calls.
    private sealed class LiveToolRow
    {
        private readonly Stopwatch sw = Stopwatch.StartNew();
        private readonly Action<string>? onCopy;
        private readonly StackPanel root = Col(0);
        private readonly ContentControl leadingSlot = new();
        private readonly TextBlock titleLabel = Label("", 13, Muted);
        private readonly Border dot = AgentPartBuilder.DotSeparator();
        private readonly TextBlock summaryLabel = Label("", 12.5, Muted);
        private readonly TextBlock durationLabel = Label("", 11.5, Muted);
        private readonly ContentControl inspectorHost = new() { IsVisible = false };
        private AgentStepInfo current;
        private bool expanded;
        private bool hovered;

        public Control View => root;
        public bool IsRunning => current.InProgress;

        public LiveToolRow(AgentStepInfo step, Action<string>? onCopy)
        {
            this.onCopy = onCopy;
            current = step;
            leadingSlot.Width = 16; leadingSlot.Height = 16; leadingSlot.Margin = new(0, 0, 6, 0);
            summaryLabel.TextTrimming = TextTrimming.CharacterEllipsis;
            durationLabel.Margin = new(8, 0, 0, 0);

            var header = Cells("Auto,Auto,Auto,*,Auto", "Auto",
                (leadingSlot, 0, 0), (titleLabel, 1, 0), (dot, 2, 0), (summaryLabel, 3, 0), (durationLabel, 4, 0));

            var trigger = AgentPartBuilder.FlatRowButton(header, () =>
            {
                if (!HasDetails) return;
                expanded = !expanded;
                if (expanded) inspectorHost.Content = BuildLiveInspector();
                inspectorHost.IsVisible = expanded;
                SyncLeading();
            }, "点击展开参数与返回详情");
            trigger.PointerEntered += (_, _) => { hovered = true; titleLabel.Foreground = Ink; SyncLeading(); };
            trigger.PointerExited += (_, _) => { hovered = false; titleLabel.Foreground = current.Succeeded ? Muted : Palette.Danger; SyncLeading(); };

            root.Children.Add(trigger);
            root.Children.Add(inspectorHost);
            Update(step);
        }

        private bool HasDetails => !string.IsNullOrWhiteSpace(current.RawInput) || !string.IsNullOrWhiteSpace(current.Detail) || current.Sources is { Count: > 0 };

        private Control BuildLiveInspector() => current.Sources is { Count: > 0 }
            ? AgentPartBuilder.BuildWebBlockBody(current.Sources.Select(s => new SearchSource(s.Title, s.Url, s.Snippet, s.Engine)).ToList(), name: null)
            : AgentPartBuilder.BuildIndentedInspector(current.Tool, current.RawInput, current.Detail, onCopy);

        private void SyncLeading()
        {
            if (expanded && HasDetails)
            {
                var up = Icon("down", 13, hovered ? Ink : Muted);
                up.RenderTransform = new RotateTransform(180);
                leadingSlot.Content = up;
            }
            else if (hovered && HasDetails)
            {
                leadingSlot.Content = Icon("down", 13, Ink);
            }
            else if (current.ApprovalStatus == "pending")
            {
                leadingSlot.Content = Icon("plug", 13.5, Palette.Warning);
            }
            else if (current.InProgress)
            {
                leadingSlot.Content = Icon(AgentPartBuilder.ToolIconKey(current.Tool), 13.5, Accent);
            }
            else
            {
                leadingSlot.Content = Icon(current.Succeeded ? AgentPartBuilder.ToolIconKey(current.Tool) : "close",
                    13.5, current.Succeeded ? Muted : Palette.Danger);
            }
        }

        public void Update(AgentStepInfo step)
        {
            current = step;
            if (!step.InProgress) sw.Stop();
            titleLabel.Text = step.Label;
            titleLabel.Foreground = step.ApprovalStatus == "pending"
                ? Palette.Warning
                : (!step.InProgress && !step.Succeeded) ? Palette.Danger : (hovered ? Ink : Muted);
            var sum = !step.InProgress && !string.IsNullOrWhiteSpace(step.Input)
                ? $"{step.Input} → {step.Summary}"
                : step.Summary;
            summaryLabel.Text = sum;
            dot.IsVisible = sum.Length > 0;
            durationLabel.Text = step.InProgress
                ? $"{sw.Elapsed.TotalSeconds:0.0}s"
                : AgentPartBuilder.FormatDuration(step.ElapsedMs > 0 ? step.ElapsedMs : (int)sw.ElapsedMilliseconds);
            SyncLeading();
            if (expanded)
                inspectorHost.Content = BuildLiveInspector();
        }

        public void RefreshTimer()
        {
            if (current.InProgress)
                durationLabel.Text = $"{sw.Elapsed.TotalSeconds:0.0}s";
        }
    }
}

internal static class AgentPartBuilder
{
    public static Control BuildCompletedTurn(Entry entry, WidgetHost host, bool autoFold)
    {
        var (processNodes, answerBlocks) = PartitionTurn(entry);
        var container = Col(Space.Md - 2);
        bool assignedPrimaryReasoning = false;
        bool renderedSourcesInProcess = false;

        // 1. PROCESS REGION (strictly ABOVE the final response, DSH 24px borderless DisclosureRow stack)
        if (processNodes.Count > 0 || entry.Sources is { Count: > 0 })
        {
            var processStack = Col(4);
            Border? latestPlan = null;

            int searchNodeCount = processNodes.Count(n => n.Kind == "tool" && n.Tool is "web_search" or "native_web_search");
            for (int i = 0; i < processNodes.Count; i++)
            {
                var node = processNodes[i];
                if (node.Kind == "thought")
                {
                    if (string.IsNullOrWhiteSpace(node.Text)) continue;
                    bool isPrimary = !assignedPrimaryReasoning;
                    assignedPrimaryReasoning = true;
                    processStack.Children.Add(BuildSettledReasoningRow(node.Text, node.ElapsedMs, startExpanded: !autoFold, isPrimary));
                }
                else if (node.Kind == "plan")
                {
                    var plan = TryBuildPlanBlock(node.RawInput ?? node.Text);
                    if (plan != null)
                    {
                        if (latestPlan != null)
                        {
                            int idx = processStack.Children.IndexOf(latestPlan);
                            if (idx >= 0) processStack.Children[idx] = plan;
                            else processStack.Children.Add(plan);
                        }
                        else processStack.Children.Add(plan);
                        latestPlan = plan;
                    }
                }
                else if (node.Kind == "tool")
                {
                    bool isSearchRow = node.Tool is "web_search" or "native_web_search";
                    if (isSearchRow && searchNodeCount == 1 && !renderedSourcesInProcess && entry.Sources is { Count: > 0 })
                    {
                        renderedSourcesInProcess = true;
                        processStack.Children.Add(BuildWebSearchDisclosureRow(node, entry.Sources, startExpanded: !autoFold));
                    }
                    else
                    {
                        processStack.Children.Add(BuildSettledToolRow(node, host.OnCopy));
                    }
                }
                else if (node.Kind == "text")
                {
                    // Genuine mid-loop commentary spoken BEFORE subsequent tool calls
                    if (!string.IsNullOrWhiteSpace(node.Text))
                        foreach (var b in RichText.Blocks(node.Text, host))
                            processStack.Children.Add(b);
                }
            }

            // When multiple web_search calls ran (or native search / read_webpage returned sources without a single search node),
            // render one clean consolidated DSH WebBlock row at the bottom of the Process Region — strictly ABOVE the final answer!
            if (!renderedSourcesInProcess && entry.Sources is { Count: > 0 })
            {
                renderedSourcesInProcess = true;
                var synthetic = new TraceNode("tool", $"已参考 {entry.Sources.Count} 篇网页来源", "native_web_search", "参考来源");
                processStack.Children.Add(BuildWebSearchDisclosureRow(synthetic, entry.Sources, startExpanded: !autoFold));
            }

            if (processStack.Children.Count > 0)
            {
                // Subtle DSH 0.5px bottom hairline separating process ledger from the final response
                var processSection = new Border
                {
                    Child = processStack,
                    Padding = new Thickness(0, 0, 0, Space.Sm),
                    BorderBrush = Line,
                    BorderThickness = new Thickness(0, 0, 0, 1)
                };
                container.Children.Add(processSection);
            }
        }

        // 2. FINAL RESPONSE REGION (clean, unobstructed Markdown + Math + Intelligent UI)
        foreach (var text in answerBlocks)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            foreach (var block in RichText.Blocks(text, host))
                container.Children.Add(block);
        }

        return container;
    }

    // Separates chronological Process nodes (thoughts, plans, tools, mid-loop commentary) from the Final Answer prose.
    // Enforces DeepSeek Harness's turn-enclosure invariant: trailing native_web_search metadata NEVER leaks after the reply.
    private static (List<TraceNode> Process, List<string> FinalAnswer) PartitionTurn(Entry entry)
    {
        var raw = new List<TraceNode>();
        if (entry.Trace is { Count: > 0 })
            raw.AddRange(entry.Trace);
        else
        {
            if (!string.IsNullOrWhiteSpace(entry.Reasoning))
                raw.Add(new TraceNode("thought", entry.Reasoning));
            if (entry.AgentSteps is { Count: > 0 })
                foreach (var s in entry.AgentSteps)
                    raw.Add(new TraceNode("tool", s.Summary, s.Tool, s.Label, s.Input, s.Detail, s.Succeeded, s.ElapsedMs));
            if (!string.IsNullOrWhiteSpace(entry.Text))
                raw.Add(new TraceNode("text", entry.Text));
        }

        // Re-anchor any late-arriving native_web_search citation node BEFORE the final text block.
        var process = new List<TraceNode>();
        var finalTexts = new List<string>();
        int lastNonTextProcessIndex = -1;
        for (int i = 0; i < raw.Count; i++)
        {
            var n = raw[i];
            if (n.Kind != "text" && !(n.Kind == "tool" && n.Tool == "native_web_search"))
                lastNonTextProcessIndex = i;
        }

        for (int i = 0; i < raw.Count; i++)
        {
            var n = raw[i];
            if (n.Kind == "tool" && n.Tool == "native_web_search")
            {
                // Always belongs in process region (never after final answer!)
                process.Add(n);
                continue;
            }
            if (n.Kind == "text" && i > lastNonTextProcessIndex)
            {
                finalTexts.Add(n.Text);
            }
            else
            {
                process.Add(n);
            }
        }

        if (finalTexts.Count == 0 && !string.IsNullOrWhiteSpace(entry.Text))
            finalTexts.Add(entry.Text);
        return (process, finalTexts);
    }

    // DSH ReasoningRow: flat 24px row, hover icon->chevron swap, 22px indented body with NO gray card box.
    private static Control BuildSettledReasoningRow(string reasoning, int elapsedMs, bool startExpanded, bool isPrimary)
    {
        var trimmed = reasoning.Trim();
        var blocks = Col(Space.Xs + 2);
        foreach (var block in RichText.Blocks(trimmed))
        {
            if (block is SelectableTextBlock tb)
            {
                tb.Foreground = Muted;
                tb.FontSize = 13;
                if (!double.IsNaN(tb.LineHeight)) tb.LineHeight = 21;
            }
            blocks.Children.Add(block);
        }
        var rail = new Border
        {
            Width = 1.5, CornerRadius = new(1), Background = Line,
            Margin = new(7, 3, 13, 3), VerticalAlignment = VerticalAlignment.Stretch
        };
        var body = new Border
        {
            Child = Cells("Auto,*", "Auto", (rail, 0, 0), (blocks, 1, 0)),
            Padding = new Thickness(0, 4, 0, 6),
            IsVisible = startExpanded
        };
        if (isPrimary) body.Name = "ReasoningBody";

        var dur = FormatDuration(elapsedMs);
        string title = dur.Length > 0 ? $"已思考 {dur}" : "思考过程";
        var preview = FirstLinePreview(trimmed);
        var leadingSlot = new ContentControl { Width = 16, Height = 16, Margin = new(0, 0, 6, 0) };
        var titleLbl = Label(title, 13, Muted);
        var dot = DotSeparator();
        var previewLbl = Label(preview, 12.5, Muted);
        previewLbl.TextTrimming = TextTrimming.CharacterEllipsis;
        bool hovered = false;

        void Sync()
        {
            bool open = body.IsVisible;
            dot.IsVisible = previewLbl.IsVisible = !open && preview.Length > 0;
            titleLbl.Foreground = hovered ? Ink : Muted;
            if (open)
            {
                var up = Icon("down", 13, hovered ? Ink : Muted);
                up.RenderTransform = new RotateTransform(180);
                leadingSlot.Content = up;
            }
            else if (hovered) leadingSlot.Content = Icon("down", 13, Ink);
            else leadingSlot.Content = Icon("spark", 13.5, Muted);
        }
        Sync();

        var header = Cells("Auto,Auto,Auto,*", "Auto",
            (leadingSlot, 0, 0), (titleLbl, 1, 0), (dot, 2, 0), (previewLbl, 3, 0));
        var toggle = FlatRowButton(header, () =>
        {
            body.IsVisible = !body.IsVisible;
            Sync();
        }, "展开或收起思考过程", isPrimary ? "ReasoningToggle" : null);
        toggle.PointerEntered += (_, _) => { hovered = true; Sync(); };
        toggle.PointerExited += (_, _) => { hovered = false; Sync(); };

        return Col(0, toggle, body);
    }

    // DSH WebBlock body (22px indented clickable source list, shared by live & settled search rows)
    internal static Border BuildWebBlockBody(IReadOnlyList<SearchSource> sources, string? name = "SourcesBody", bool startExpanded = true)
    {
        var list = Col(4);
        for (int i = 0; i < sources.Count; i++)
        {
            var src = sources[i];
            string host = Uri.TryCreate(src.Url, UriKind.Absolute, out var u) ? u.Host : src.Url;
            var idxLbl = Label($"{i + 1}.", 12, Muted, FontWeight.Medium);
            idxLbl.MinWidth = 20;
            var titleLbl = Label(src.Title, 12.5, Ink, FontWeight.Medium);
            titleLbl.TextTrimming = TextTrimming.CharacterEllipsis;
            var hostLbl = Label(host, 11.5, Muted);
            var col = Col(1, Cells("*,Auto", "Auto", (titleLbl, 0, 0), (hostLbl, 1, 0)));
            hostLbl.Margin = new(8, 0, 0, 0);
            if (!string.IsNullOrWhiteSpace(src.Snippet))
            {
                var snip = Label(src.Snippet, 12, Muted);
                snip.TextWrapping = TextWrapping.Wrap;
                snip.MaxLines = 1;
                col.Children.Add(snip);
            }
            var row = Cells("Auto,*", "Auto", (idxLbl, 0, 0), (col, 1, 0));
            var url = src.Url;
            var linkBtn = ButtonOf(row, () => ResponseStatus.OpenExternalUrl(url), src.Url, name != null ? $"SourceItem:{i}" : null);
            linkBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            linkBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            linkBtn.Padding = new(6, 4);
            linkBtn.CornerRadius = new(6);
            list.Children.Add(linkBtn);
        }

        var rail = new Border
        {
            Width = 1.5, CornerRadius = new(1), Background = Line,
            Margin = new(7, 3, 13, 3), VerticalAlignment = VerticalAlignment.Stretch
        };
        return new Border
        {
            Name = name,
            Child = Cells("Auto,*", "Auto", (rail, 0, 0), (list, 1, 0)),
            Padding = new Thickness(0, 4, 0, 6),
            IsVisible = startExpanded
        };
    }

    // DSH WebBlock integrated directly into a flat 24px DisclosureRow above the answer.
    private static Control BuildWebSearchDisclosureRow(TraceNode node, IReadOnlyList<SearchSource> sources, bool startExpanded)
    {
        var body = BuildWebBlockBody(sources, "SourcesBody", startExpanded);

        var leadingSlot = new ContentControl { Width = 16, Height = 16, Margin = new(0, 0, 6, 0) };
        var titleLbl2 = Label(node.Label is { Length: > 0 } ? node.Label : "联网搜索", 13, Muted);
        var dot = DotSeparator();
        var summaryStr = !string.IsNullOrWhiteSpace(node.Input)
            ? $"{node.Input} · {sources.Count} 篇来源"
            : $"已检索 {sources.Count} 篇参考来源";
        var summaryLbl = Label(summaryStr, 12.5, Muted);
        summaryLbl.TextTrimming = TextTrimming.CharacterEllipsis;
        var durLbl = Label(FormatDuration(node.ElapsedMs), 11.5, Muted);
        durLbl.Margin = new(8, 0, 0, 0);
        bool hovered = false;

        void Sync()
        {
            bool open = body.IsVisible;
            titleLbl2.Foreground = hovered ? Ink : Muted;
            if (open)
            {
                var up = Icon("down", 13, hovered ? Ink : Muted);
                up.RenderTransform = new RotateTransform(180);
                leadingSlot.Content = up;
            }
            else if (hovered) leadingSlot.Content = Icon("down", 13, Ink);
            else leadingSlot.Content = Icon("globe", 13.5, Muted);
        }
        Sync();

        var header = Cells("Auto,Auto,Auto,*,Auto", "Auto",
            (leadingSlot, 0, 0), (titleLbl2, 1, 0), (dot, 2, 0), (summaryLbl, 3, 0), (durLbl, 4, 0));
        var toggle = FlatRowButton(header, () =>
        {
            body.IsVisible = !body.IsVisible;
            Sync();
        }, "展开或收起联网参考来源", "SourcesToggle");
        toggle.PointerEntered += (_, _) => { hovered = true; Sync(); };
        toggle.PointerExited += (_, _) => { hovered = false; Sync(); };

        return Col(0, toggle, body);
    }

    // DSH CommandStatusRow: flat 24px borderless tool row, indented inspector on click.
    private static Control BuildSettledToolRow(TraceNode node, Action<string>? onCopy)
    {
        bool hasInspector = !string.IsNullOrWhiteSpace(node.RawInput) || !string.IsNullOrWhiteSpace(node.Detail) || !string.IsNullOrWhiteSpace(node.Input);
        var leadingSlot = new ContentControl { Width = 16, Height = 16, Margin = new(0, 0, 6, 0) };
        var titleLbl = Label(node.Label ?? node.Tool ?? "工具", 13, node.Succeeded ? Muted : Palette.Danger);
        var dot = DotSeparator();
        var summaryStr = !string.IsNullOrWhiteSpace(node.Input) ? $"{node.Input} → {node.Text}" : node.Text;
        var summaryLbl = Label(summaryStr, 12.5, node.ApprovalStatus == "denied" ? Palette.Danger : Muted);
        summaryLbl.TextTrimming = TextTrimming.CharacterEllipsis;
        var durLbl = Label(FormatDuration(node.ElapsedMs), 11.5, Muted);
        durLbl.Margin = new(8, 0, 0, 0);
        var inspector = new ContentControl { IsVisible = false };
        bool hovered = false;

        void Sync()
        {
            bool open = inspector.IsVisible;
            titleLbl.Foreground = !node.Succeeded ? Palette.Danger : (hovered ? Ink : Muted);
            if (open && hasInspector)
            {
                var up = Icon("down", 13, hovered ? Ink : Muted);
                up.RenderTransform = new RotateTransform(180);
                leadingSlot.Content = up;
            }
            else if (hovered && hasInspector) leadingSlot.Content = Icon("down", 13, Ink);
            else leadingSlot.Content = Icon(node.Succeeded ? ToolIconKey(node.Tool ?? "") : "close", 13.5, node.Succeeded ? Muted : Palette.Danger);
        }
        Sync();

        var header = Cells("Auto,Auto,Auto,*,Auto", "Auto",
            (leadingSlot, 0, 0), (titleLbl, 1, 0), (dot, 2, 0), (summaryLbl, 3, 0), (durLbl, 4, 0));
        var trigger = FlatRowButton(header, () =>
        {
            if (!hasInspector) return;
            if (inspector.Content == null)
                inspector.Content = BuildIndentedInspector(node.Tool, node.RawInput ?? node.Input, node.Detail ?? node.Text, onCopy);
            inspector.IsVisible = !inspector.IsVisible;
            Sync();
        }, hasInspector ? "点击查看参数与返回详情" : "", "ToolCallRow");
        trigger.PointerEntered += (_, _) => { hovered = true; Sync(); };
        trigger.PointerExited += (_, _) => { hovered = false; Sync(); };

        return Col(0, trigger, inspector);
    }

    // DSH indented 22px body: parses tool inputs & outputs into clean, human-readable UI (never dumps raw JSON!)
    public static Control BuildIndentedInspector(string? toolName, string? rawInput, string? output, Action<string>? onCopy)
    {
        var tool = (toolName ?? "").ToLowerInvariant();
        var box = Col(8);

        // 1. Parsed input parameters (localized labels, clean formatting, zero raw JSON syntax)
        if (!string.IsNullOrWhiteSpace(rawInput))
        {
            var kvPanel = BuildParsedInputPanel(tool, rawInput);
            if (kvPanel != null) box.Children.Add(kvPanel);
        }

        // 2. Parsed output (specialized per tool: vector LaTeX for math_verify, clickable links for web_search,
        //    readable prose for read_webpage/memory, structured key-value for generic JSON MCP outputs)
        if (!string.IsNullOrWhiteSpace(output))
        {
            Control? parsedOutput = tool switch
            {
                "math_verify" => TryBuildMathResultView(output, onCopy),
                "web_search" => TryBuildSearchResultView(output),
                "read_webpage" => BuildReadableOutputView(output, onCopy),
                "recall_memory" or "save_mistake" or "save_memory" => BuildReadableOutputView(output, onCopy),
                _ => TryBuildStructuredJsonOutputView(output, onCopy) ?? BuildReadableOutputView(output, onCopy)
            };
            if (parsedOutput != null) box.Children.Add(parsedOutput);
        }

        var rail = new Border
        {
            Width = 1.5, CornerRadius = new(1), Background = Line,
            Margin = new(7, 3, 13, 3), VerticalAlignment = VerticalAlignment.Stretch
        };
        return new Border
        {
            Child = Cells("Auto,*", "Auto", (rail, 0, 0), (box, 1, 0)),
            Padding = new Thickness(0, 4, 0, 6)
        };
    }

    private static Control? BuildParsedInputPanel(string tool, string rawInput)
    {
        var kvPanel = Col(3);
        bool parsed = false;
        try
        {
            using var doc = JsonDocument.Parse(rawInput);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in doc.RootElement.EnumerateObject())
                {
                    if (p.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) continue;
                    string val = FormatParamValue(tool, p.Name, p.Value);
                    if (string.IsNullOrWhiteSpace(val)) continue;
                    var kLbl = Label(TranslateParamKey(tool, p.Name), 12, Muted, FontWeight.Medium);
                    kLbl.MinWidth = 64;
                    kLbl.Margin = new(0, 0, 10, 0);
                    var vLbl = new SelectableTextBlock
                    {
                        Text = val, FontSize = 12.5, Foreground = Ink, TextWrapping = TextWrapping.Wrap
                    };
                    kvPanel.Children.Add(Cells("Auto,*", "Auto", (kLbl, 0, 0), (vLbl, 1, 0)));
                    parsed = true;
                }
            }
        }
        catch { }

        if (!parsed)
        {
            kvPanel.Children.Add(new SelectableTextBlock
            {
                Text = rawInput, FontSize = 12.5, Foreground = Ink, TextWrapping = TextWrapping.Wrap
            });
        }
        return kvPanel.Children.Count > 0 ? kvPanel : null;
    }

    private static Control? TryBuildMathResultView(string output, Action<string>? onCopy)
    {
        try
        {
            using var doc = JsonDocument.Parse(output);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("ok", out var okEl)) return null;

            bool ok = okEl.ValueKind == JsonValueKind.True;
            string? res = r.TryGetProperty("result", out var re) && re.ValueKind == JsonValueKind.String ? re.GetString()?.Trim() : null;
            string? latex = r.TryGetProperty("latex", out var le) && le.ValueKind == JsonValueKind.String ? le.GetString()?.Trim() : null;
            string? num = r.TryGetProperty("numerical", out var ne) && ne.ValueKind == JsonValueKind.String ? ne.GetString()?.Trim() : null;
            string? err = r.TryGetProperty("error", out var ee) && ee.ValueKind == JsonValueKind.String ? ee.GetString()?.Trim() : null;

            var content = Col(6);
            if (ok)
            {
                // Render real vector LaTeX formula when available!
                if (!string.IsNullOrWhiteSpace(latex))
                {
                    var formulaHost = new StackPanel { Spacing = 4 };
                    foreach (var b in RichText.Blocks($"$${latex}$$"))
                        formulaHost.Children.Add(b);
                    content.Children.Add(formulaHost);
                }

                if (!string.IsNullOrWhiteSpace(res))
                {
                    var resKey = Label("结果", 12, Muted, FontWeight.Medium);
                    resKey.MinWidth = 56; resKey.Margin = new(0, 0, 8, 0);
                    var resLbl = new SelectableTextBlock { Text = res, FontSize = 12.5, Foreground = Ink, TextWrapping = TextWrapping.Wrap };
                    content.Children.Add(Cells("Auto,*", "Auto", (resKey, 0, 0), (resLbl, 1, 0)));
                }
                if (!string.IsNullOrWhiteSpace(num) && !string.Equals(num, res, StringComparison.OrdinalIgnoreCase))
                {
                    var numKey = Label("数值近似", 12, Muted, FontWeight.Medium);
                    numKey.MinWidth = 56; numKey.Margin = new(0, 0, 8, 0);
                    var numLbl = new SelectableTextBlock { Text = num, FontSize = 12.5, Foreground = Ink, TextWrapping = TextWrapping.Wrap };
                    content.Children.Add(Cells("Auto,*", "Auto", (numKey, 0, 0), (numLbl, 1, 0)));
                }
            }
            else
            {
                var errLbl = new SelectableTextBlock
                {
                    Text = string.IsNullOrWhiteSpace(err) ? "符号验算未能直接化简此表达式" : err,
                    FontSize = 12.5, Foreground = Palette.Danger, TextWrapping = TextWrapping.Wrap
                };
                content.Children.Add(errLbl);
            }

            if (content.Children.Count == 0) return null;

            string copyPayload = !string.IsNullOrWhiteSpace(res) ? res : (!string.IsNullOrWhiteSpace(num) ? num : (err ?? output));
            Control blockContent = content;
            if (onCopy != null)
            {
                var cp = IconButton("copy", "复制验算结果", () => onCopy(copyPayload), size: 12.5, color: Muted);
                cp.Width = cp.Height = 24;
                cp.HorizontalAlignment = HorizontalAlignment.Right;
                cp.VerticalAlignment = VerticalAlignment.Top;
                blockContent = new Grid { Children = { content, cp } };
            }
            var card = Card(blockContent, 8, Subtle);
            card.Padding = new(12, 8);
            return card;
        }
        catch { return null; }
    }

    private static Control? TryBuildSearchResultView(string output)
    {
        var parsed = new List<SearchSource>();
        var rx = new System.Text.RegularExpressions.Regex(@"^-\s*(?:\[\d+\]\s*)?\[(?<title>[^\]]+)\]\((?<url>https?://[^)\s]+)\)(?:\s*—\s*(?<snip>.+))?$");
        foreach (var rawLine in output.Split('\n'))
        {
            var m = rx.Match(rawLine.Trim());
            if (!m.Success) continue;
            parsed.Add(new SearchSource(
                m.Groups["title"].Value.Trim(),
                m.Groups["url"].Value.Trim(),
                m.Groups["snip"].Success ? m.Groups["snip"].Value.Trim() : null));
        }
        if (parsed.Count == 0) return BuildReadableOutputView(output, null);

        var list = Col(3);
        for (int i = 0; i < parsed.Count; i++)
        {
            var src = parsed[i];
            string host = Uri.TryCreate(src.Url, UriKind.Absolute, out var u) ? u.Host : src.Url;
            var idxLbl = Label($"{i + 1}.", 12, Muted, FontWeight.Medium);
            idxLbl.MinWidth = 20;
            var titleLbl = Label(src.Title, 12.5, Ink, FontWeight.Medium);
            titleLbl.TextTrimming = TextTrimming.CharacterEllipsis;
            var hostLbl = Label(host, 11.5, Muted);
            hostLbl.Margin = new(8, 0, 0, 0);
            var col = Col(1, Cells("*,Auto", "Auto", (titleLbl, 0, 0), (hostLbl, 1, 0)));
            if (!string.IsNullOrWhiteSpace(src.Snippet))
            {
                var snip = Label(src.Snippet, 12, Muted);
                snip.TextWrapping = TextWrapping.Wrap;
                snip.MaxLines = 1;
                col.Children.Add(snip);
            }
            var url = src.Url;
            var btn = ButtonOf(Cells("Auto,*", "Auto", (idxLbl, 0, 0), (col, 1, 0)), () => ResponseStatus.OpenExternalUrl(url), src.Url);
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.Padding = new(6, 4);
            btn.CornerRadius = new(6);
            list.Children.Add(btn);
        }
        return list;
    }

    private static Control? TryBuildStructuredJsonOutputView(string output, Action<string>? onCopy)
    {
        var trimmed = output.Trim();
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('[')) return null;
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var panel = Col(3);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in doc.RootElement.EnumerateObject())
                {
                    if (p.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) continue;
                    string val = FormatJsonValueReadable(p.Value);
                    if (string.IsNullOrWhiteSpace(val)) continue;
                    var kLbl = Label(TranslateParamKey("", p.Name), 12, Muted, FontWeight.Medium);
                    kLbl.MinWidth = 64; kLbl.Margin = new(0, 0, 10, 0);
                    var vLbl = new SelectableTextBlock { Text = val, FontSize = 12.5, Foreground = Ink, TextWrapping = TextWrapping.Wrap };
                    panel.Children.Add(Cells("Auto,*", "Auto", (kLbl, 0, 0), (vLbl, 1, 0)));
                }
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                int i = 0;
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    i++;
                    var line = new SelectableTextBlock { Text = $"{i}. {FormatJsonValueReadable(item)}", FontSize = 12.5, Foreground = Ink, TextWrapping = TextWrapping.Wrap };
                    panel.Children.Add(line);
                    if (i >= 12) break;
                }
            }
            if (panel.Children.Count == 0) return null;
            var scroll = new ScrollViewer
            {
                Content = panel, MaxHeight = 160,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            Control blockContent = scroll;
            if (onCopy != null)
            {
                var cp = IconButton("copy", "复制结果", () => onCopy(trimmed), size: 12.5, color: Muted);
                cp.Width = cp.Height = 24;
                cp.HorizontalAlignment = HorizontalAlignment.Right;
                cp.VerticalAlignment = VerticalAlignment.Top;
                blockContent = new Grid { Children = { scroll, cp } };
            }
            var card = Card(blockContent, 8, Subtle);
            card.Padding = new(10, 7);
            return card;
        }
        catch { return null; }
    }

    private static Control BuildReadableOutputView(string output, Action<string>? onCopy)
    {
        var outText = new SelectableTextBlock
        {
            Text = output.Trim(), FontSize = 12.5, LineHeight = 19, Foreground = Muted, TextWrapping = TextWrapping.Wrap
        };
        var scroll = new ScrollViewer
        {
            Content = outText, MaxHeight = 160,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Control outContent = scroll;
        if (onCopy != null)
        {
            var cp = IconButton("copy", "复制返回内容", () => onCopy(output), size: 12.5, color: Muted);
            cp.Width = cp.Height = 24;
            cp.HorizontalAlignment = HorizontalAlignment.Right;
            cp.VerticalAlignment = VerticalAlignment.Top;
            outContent = new Grid { Children = { scroll, cp } };
        }
        var outBlock = Card(outContent, 8, Subtle);
        outBlock.Padding = new(10, 7);
        return outBlock;
    }

    private static string TranslateParamKey(string tool, string key) => key.ToLowerInvariant() switch
    {
        "operation" => "运算",
        "expression" => "表达式",
        "variable" => "变量",
        "extra" => "附加参数",
        "queries" or "query" => "检索词",
        "max_results" => "返回条数",
        "urls" or "url" => "网页链接",
        "topic" => "检索主题",
        "subject" => "学科",
        "question" => "题目",
        "root_cause" => "错因",
        "takeaway" => "要点",
        "category" => "类别",
        "content" => "内容",
        "title" => "标题",
        "result" => "结果",
        "numerical" => "数值近似",
        "error" => "说明",
        "status" => "状态",
        _ => key
    };

    private static string FormatParamValue(string tool, string key, JsonElement value)
    {
        if (tool == "math_verify" && key.Equals("operation", StringComparison.OrdinalIgnoreCase) && value.ValueKind == JsonValueKind.String)
            return TranslateMathOp(value.GetString());
        if (tool == "save_memory" && key.Equals("category", StringComparison.OrdinalIgnoreCase) && value.ValueKind == JsonValueKind.String)
            return value.GetString()?.ToLowerInvariant() switch
            {
                "profile" => "学习背景",
                "goal" => "学习目标",
                "strength" => "已掌握",
                "weakness" => "薄弱项",
                var other => other ?? ""
            };
        return FormatJsonValueReadable(value);
    }

    private static string TranslateMathOp(string? op) => (op ?? "").ToLowerInvariant() switch
    {
        "simplify" => "化简",
        "evaluate" => "求值",
        "expand" => "展开",
        "factor" => "因式分解",
        "solve" => "解方程",
        "differentiate" => "求导",
        "integrate" => "积分",
        "limit" => "求极限",
        "verify_equality" => "恒等核验",
        var other => other
    };

    private static string FormatJsonValueReadable(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.True => "是",
        JsonValueKind.False => "否",
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.Array => string.Join("、", value.EnumerateArray().Select(FormatJsonValueReadable).Where(s => !string.IsNullOrWhiteSpace(s))),
        JsonValueKind.Object => string.Join("；", value.EnumerateObject()
            .Where(p => p.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            .Select(p => $"{TranslateParamKey("", p.Name)}: {FormatJsonValueReadable(p.Value)}")),
        _ => ""
    };

    public static Border? TryBuildPlanBlock(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("steps", out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0)
                return null;
            string title = doc.RootElement.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString())
                ? t.GetString()! : "执行计划";
            var items = Col(4);
            int total = 0, done = 0;
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var st = item.TryGetProperty("status", out var se) && se.ValueKind == JsonValueKind.String ? se.GetString() : "pending";
                var text = item.TryGetProperty("title", out var te) && te.ValueKind == JsonValueKind.String ? te.GetString() : "";
                if (string.IsNullOrWhiteSpace(text)) continue;
                total++;
                if (st == "done") done++;
                Control marker = st switch
                {
                    "done" => Icon("check", 13, Accent),
                    "in_progress" => Icon("spark", 13, Palette.Warning),
                    _ => new Border { Width = 9, Height = 9, CornerRadius = new(4.5), BorderBrush = Muted, BorderThickness = new(1.4), Margin = new(2, 0) }
                };
                var lbl = Label(text, 12.5, st == "done" ? Muted : Ink, st == "in_progress" ? FontWeight.Medium : FontWeight.Normal);
                lbl.TextWrapping = TextWrapping.Wrap;
                items.Children.Add(Row(7, marker, lbl));
            }
            if (total == 0) return null;
            var header = Row(6, Icon("steps", 13.5, Muted), Label($"{title} · {done}/{total}", 12.5, Muted, FontWeight.Medium));
            var rail = new Border { Width = 1.5, CornerRadius = new(1), Background = Line, Margin = new(7, 2, 13, 2) };
            return new Border
            {
                Name = "AgentPlanCard",
                Child = Col(4, header, Cells("Auto,*", "Auto", (rail, 0, 0), (items, 1, 0))),
                Padding = new Thickness(0, 2, 0, 4)
            };
        }
        catch { return null; }
    }

    public static Border BuildApprovalCard(AgentApprovalRequest req, Action<ApprovalDecision> decide)
    {
        var title = Row(7, Icon("plug", 14, Palette.Warning), Label($"需要审批：{req.DisplayLabel}", 13, Ink, FontWeight.SemiBold));
        var desc = Label(string.IsNullOrWhiteSpace(req.InputSummary) ? req.RawArguments : $"参数：{req.InputSummary}", 12.5, Muted);
        desc.TextWrapping = TextWrapping.Wrap;

        var allowOnce = ButtonOf(Label("允许本次", 12.5, Palette.OnAction, FontWeight.Medium), () => decide(ApprovalDecision.AllowOnce), "", "ApproveToolOnce");
        allowOnce.Background = Palette.Action; allowOnce.Padding = new(12, 5);
        var allowAlways = ButtonOf(Label("本会话始终允许", 12.5, Accent, FontWeight.Medium), () => decide(ApprovalDecision.AllowAlways), "", "ApproveToolAlways");
        allowAlways.Background = Selected; allowAlways.Padding = new(12, 5);
        var deny = ButtonOf(Label("拒绝", 12.5, Palette.Danger, FontWeight.Medium), () => decide(ApprovalDecision.Deny), "", "DenyTool");
        deny.Background = Palette.DangerFill; deny.Padding = new(12, 5);

        var card = Card(Col(Space.Sm, title, desc, Row(Space.Sm, allowOnce, allowAlways, deny)), 10, Surface);
        card.Name = "ToolApprovalCard";
        card.BorderBrush = Palette.Warning; card.BorderThickness = new(1.2);
        card.Padding = new(12, 10);
        return card;
    }

    internal static Button FlatRowButton(Control content, Action click, string tip, string? id = null)
    {
        var b = new Button
        {
            Name = id,
            Content = content,
            Padding = new Thickness(0, 2),
            MinHeight = 24,
            MinWidth = 0,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        if (tip.Length > 0) ToolTip.SetTip(b, tip);
        b.Resources["ButtonBackgroundPointerOver"] = Brushes.Transparent;
        b.Resources["ButtonBackgroundPressed"] = Brushes.Transparent;
        b.Click += (_, _) => click();
        return b;
    }

    internal static LinearGradientBrush CreateTextShimmer() => new()
    {
        StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop { Offset = 0 },
            new GradientStop { Offset = 0 },
            new GradientStop { Offset = 0.15 },
            new GradientStop { Offset = 0.3 },
            new GradientStop { Offset = 1 }
        }
    };

    internal static void UpdateTextShimmer(LinearGradientBrush brush, double sweep)
    {
        var baseColor = Muted is ISolidColorBrush sb ? sb.Color : Color.Parse("#6F7278");
        var hiColor = Ink is ISolidColorBrush ib ? ib.Color : Colors.Black;
        double band = 0.28;
        brush.GradientStops[0].Color = baseColor; brush.GradientStops[0].Offset = 0;
        brush.GradientStops[1].Color = baseColor; brush.GradientStops[1].Offset = Math.Clamp(sweep - band, 0, 1);
        brush.GradientStops[2].Color = hiColor;   brush.GradientStops[2].Offset = Math.Clamp(sweep, 0, 1);
        brush.GradientStops[3].Color = baseColor; brush.GradientStops[3].Offset = Math.Clamp(sweep + band, 0, 1);
        brush.GradientStops[4].Color = baseColor; brush.GradientStops[4].Offset = 1;
    }

    internal static Border DotSeparator() => new()
    {
        Width = 2.5, Height = 2.5, CornerRadius = new(2), Background = Muted, Opacity = 0.65,
        Margin = new Thickness(7, 0), VerticalAlignment = VerticalAlignment.Center
    };

    internal static string FirstLinePreview(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Replace("**", "").Trim();
            if (line.Length > 0) return line.Length > 86 ? line[..86] + "…" : line;
        }
        return "";
    }

    internal static string LatestLinePreview(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            var line = lines[i].Replace("**", "").Trim();
            if (line.Length > 0) return line.Length > 86 ? line[..86] + "…" : line;
        }
        return "";
    }

    public static string ToolIconKey(string toolName) => toolName.ToLowerInvariant() switch
    {
        "math_verify" => "math",
        "web_search" or "native_web_search" => "globe",
        "read_webpage" => "doc",
        "update_plan" => "steps",
        "recall_memory" or "save_mistake" or "save_memory" => "book",
        _ => "plug"
    };

    public static string FormatDuration(int elapsedMs) => elapsedMs switch
    {
        <= 0 => "",
        < 1000 => $"{elapsedMs}ms",
        _ => $"{elapsedMs / 1000.0:0.0}s"
    };
}
