using System.Text;
using System.Text.Json;

namespace Taiye.Storage;

public sealed record LearnerFact(
    string Id,
    string Category,
    string Content,
    DateTime UpdatedAt);

public sealed class MistakeRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Subject { get; set; } = "综合";
    public string Topic { get; set; } = "";
    public string Question { get; set; } = "";
    public string RootCause { get; set; } = "";
    public string Takeaway { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? LastReviewedAt { get; set; }
    // SuperMemo SM-2 spaced repetition state
    public int Repetitions { get; set; }
    public int IntervalDays { get; set; }
    public double Easiness { get; set; } = 2.5;
    public DateTime NextReviewAt { get; set; } = DateTime.Now.AddDays(1);

    public bool IsDue(DateTime? now = null) => NextReviewAt <= (now ?? DateTime.Now);

    // Canonical SuperMemo SM-2 review update: quality 0..5 (<3 resets repetitions; >=3 advances interval).
    public void RecordReview(int quality, DateTime? now = null)
    {
        var current = now ?? DateTime.Now;
        int q = Math.Clamp(quality, 0, 5);
        LastReviewedAt = current;
        if (q < 3)
        {
            Repetitions = 0;
            IntervalDays = 1;
        }
        else
        {
            Repetitions++;
            IntervalDays = Repetitions switch
            {
                1 => 1,
                2 => 6,
                _ => Math.Max(1, (int)Math.Round(IntervalDays * Easiness))
            };
        }
        Easiness = Math.Max(1.3, Easiness + (0.1 - (5 - q) * (0.08 + (5 - q) * 0.02)));
        NextReviewAt = current.AddDays(IntervalDays);
    }
}

public sealed class MemorySnapshot
{
    public List<LearnerFact> Facts { get; set; } = [];
    public List<MistakeRecord> Mistakes { get; set; } = [];
}

public sealed class LearningMemory(string folder)
{
    private readonly string path = Path.Combine(Path.GetFullPath(folder), "memory.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public MemorySnapshot Load()
    {
        try
        {
            if (!File.Exists(path)) return new MemorySnapshot();
            var data = JsonSerializer.Deserialize<MemorySnapshot>(File.ReadAllText(path));
            if (data == null) return new MemorySnapshot();
            data.Facts ??= [];
            data.Mistakes ??= [];
            return data;
        }
        catch { return new MemorySnapshot(); }
    }

    public void Save(MemorySnapshot snapshot)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, Options));
            try { File.Move(temp, path, overwrite: true); }
            catch (Exception ex) when (OperatingSystem.IsWindows() && ex is UnauthorizedAccessException or IOException)
            {
                if (!WindowsRename.TryReplace(temp, path)) throw;
            }
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public void Clear()
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public static string AddOrUpdateFact(MemorySnapshot snapshot, string category, string content)
    {
        var clean = content.Trim();
        if (clean.Length == 0) return "记忆内容为空，未保存。";
        var cat = category.Trim().ToLowerInvariant() is "profile" or "goal" or "strength" or "weakness"
            ? category.Trim().ToLowerInvariant()
            : "profile";
        var existing = snapshot.Facts.FirstOrDefault(f => f.Content.Equals(clean, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            snapshot.Facts.Remove(existing);
            snapshot.Facts.Insert(0, existing with { Category = cat, UpdatedAt = DateTime.Now });
            return $"已更新学习记忆：{clean}";
        }
        snapshot.Facts.Insert(0, new LearnerFact(Guid.NewGuid().ToString("N")[..8], cat, clean, DateTime.Now));
        if (snapshot.Facts.Count > 40) snapshot.Facts.RemoveRange(40, snapshot.Facts.Count - 40);
        return $"已保存学习记忆：{clean}";
    }

    public static MistakeRecord AddMistake(MemorySnapshot snapshot, string subject, string topic, string question, string rootCause, string takeaway)
    {
        var record = new MistakeRecord
        {
            Subject = string.IsNullOrWhiteSpace(subject) ? "综合" : subject.Trim(),
            Topic = string.IsNullOrWhiteSpace(topic) ? "重点难点" : topic.Trim(),
            Question = question.Trim(),
            RootCause = rootCause.Trim(),
            Takeaway = takeaway.Trim(),
            CreatedAt = DateTime.Now,
            NextReviewAt = DateTime.Now.AddDays(1)
        };
        snapshot.Mistakes.Insert(0, record);
        if (snapshot.Mistakes.Count > 200) snapshot.Mistakes.RemoveRange(200, snapshot.Mistakes.Count - 200);
        return record;
    }

    public static string BuildPromptSummary(MemorySnapshot snapshot)
    {
        if (snapshot.Facts.Count == 0 && snapshot.Mistakes.Count == 0) return "";
        var sb = new StringBuilder();
        sb.AppendLine("【已保存的学生长期学习档案与错题记录（仅基于以下真实本机记录）】");
        if (snapshot.Facts.Count > 0)
        {
            sb.AppendLine("学习画像：");
            foreach (var f in snapshot.Facts.Take(8))
                sb.AppendLine($"- [{CategoryLabel(f.Category)}] {f.Content}");
        }
        var due = snapshot.Mistakes.Where(m => m.IsDue()).Take(4).ToList();
        var recent = due.Count > 0 ? due : snapshot.Mistakes.Take(4).ToList();
        if (recent.Count > 0)
        {
            sb.AppendLine(due.Count > 0 ? "待复习错题薄弱点（SM-2 到期）：" : "近期记录的错题薄弱点：");
            foreach (var m in recent)
                sb.AppendLine($"- {m.Subject} · {m.Topic}（易错根源：{m.RootCause}）");
        }
        return sb.ToString().TrimEnd();
    }

    public static string Recall(MemorySnapshot snapshot, string topic)
    {
        var sb = new StringBuilder();
        var kw = topic.Trim();
        var facts = string.IsNullOrEmpty(kw)
            ? snapshot.Facts.Take(12).ToList()
            : snapshot.Facts.Where(f => f.Content.Contains(kw, StringComparison.OrdinalIgnoreCase)).Take(8).ToList();
        var mistakes = string.IsNullOrEmpty(kw)
            ? snapshot.Mistakes.Take(10).ToList()
            : snapshot.Mistakes.Where(m =>
                m.Subject.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                m.Topic.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                m.Question.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                m.RootCause.Contains(kw, StringComparison.OrdinalIgnoreCase)).Take(10).ToList();

        if (facts.Count == 0 && mistakes.Count == 0)
            return string.IsNullOrEmpty(kw) ? "当前尚无已保存的学习记忆或错题记录。" : $"未找到与「{kw}」相关的学习记忆或错题。";

        if (facts.Count > 0)
        {
            sb.AppendLine("【学习档案】");
            foreach (var f in facts)
                sb.AppendLine($"- [{CategoryLabel(f.Category)}] {f.Content}");
        }
        if (mistakes.Count > 0)
        {
            sb.AppendLine("【错题本记录】");
            foreach (var m in mistakes)
            {
                string dueTag = m.IsDue() ? "待复习" : $"下次复习 {m.NextReviewAt:MM-dd}";
                sb.AppendLine($"- [{m.Subject} · {m.Topic} | {dueTag}] 题目：{m.Question}；根因：{m.RootCause}；要点：{m.Takeaway}");
            }
        }
        return sb.ToString().TrimEnd();
    }

    public static string CategoryLabel(string category) => category switch
    {
        "goal" => "目标",
        "strength" => "已掌握",
        "weakness" => "薄弱项",
        _ => "画像"
    };
}
