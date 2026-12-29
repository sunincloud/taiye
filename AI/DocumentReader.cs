using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;

namespace Taiye.AI;

// Multi-format document text extractor powered by PdfPig (Apache-2.0) and DocumentFormat.OpenXml (MIT).
public static class DocumentReader
{
    private const long MaxFileSizeBytes = 25 * 1024 * 1024;
    private const int MaxExtractedChars = 28_000;

    public sealed record ExtractedDocument(string FileName, string Kind, string Text, bool Truncated, int PagesOrSections);

    public static bool IsSupportedExtension(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is
            ".pdf" or ".docx" or ".pptx" or ".xlsx" or
            ".txt" or ".md" or ".csv" or ".json" or ".xml" or ".yaml" or ".yml" or
            ".py" or ".cs" or ".js" or ".ts" or ".java" or ".c" or ".cpp" or ".h" or ".hpp" or
            ".html" or ".htm" or ".css" or ".tex" or ".sql" or ".sh" or ".ps1";

    public static ExtractedDocument Read(string filePath)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists) throw new FileNotFoundException("文件不存在。", filePath);
        if (info.Length > MaxFileSizeBytes)
            throw new InvalidOperationException("文件超过 25 MB 上限，请先拆分或压缩后再上传。");

        var ext = info.Extension.ToLowerInvariant();
        return ext switch
        {
            ".pdf" => ReadPdf(filePath, info.Name),
            ".docx" => ReadDocx(filePath, info.Name),
            ".pptx" => ReadPptx(filePath, info.Name),
            ".xlsx" => ReadXlsx(filePath, info.Name),
            _ => ReadPlainText(filePath, info.Name, ext)
        };
    }

    public static string FormatForPrompt(ExtractedDocument doc)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"【附带文档：{doc.FileName}（{doc.Kind}，{doc.PagesOrSections} 节/页{(doc.Truncated ? "，已截断" : "")}）】");
        sb.AppendLine(doc.Text);
        sb.AppendLine("【文档结束】");
        return sb.ToString();
    }

    private static ExtractedDocument ReadPdf(string path, string name)
    {
        var sb = new StringBuilder();
        bool truncated = false;
        int pages = 0;
        using var doc = PdfDocument.Open(path);
        pages = doc.NumberOfPages;
        foreach (var page in doc.GetPages())
        {
            var text = page.Text?.Trim();
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (sb.Length > 0) sb.AppendLine();
            sb.AppendLine($"--- 第 {page.Number} 页 ---");
            if (AppendCapped(sb, text)) { truncated = true; break; }
        }
        return new(name, "PDF", sb.ToString().Trim(), truncated, pages);
    }

    private static ExtractedDocument ReadDocx(string path, string name)
    {
        var sb = new StringBuilder();
        bool truncated = false;
        int paragraphs = 0;
        using var doc = WordprocessingDocument.Open(path, isEditable: false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body != null)
        {
            foreach (var elem in body.Elements())
            {
                if (elem is Paragraph p)
                {
                    var text = p.InnerText?.Trim();
                    if (string.IsNullOrEmpty(text)) continue;
                    paragraphs++;
                    if (AppendCapped(sb, text + "\n")) { truncated = true; break; }
                }
                else if (elem is DocumentFormat.OpenXml.Wordprocessing.Table table)
                {
                    foreach (var row in table.Elements<TableRow>())
                    {
                        var cells = row.Elements<TableCell>().Select(c => c.InnerText.Trim());
                        var line = "| " + string.Join(" | ", cells) + " |\n";
                        paragraphs++;
                        if (AppendCapped(sb, line)) { truncated = true; break; }
                    }
                    if (truncated) break;
                }
            }
        }
        return new(name, "Word", sb.ToString().Trim(), truncated, Math.Max(1, paragraphs));
    }

    private static ExtractedDocument ReadPptx(string path, string name)
    {
        var sb = new StringBuilder();
        bool truncated = false;
        int slideCount = 0;
        using var doc = PresentationDocument.Open(path, isEditable: false);
        var pres = doc.PresentationPart;
        var slideIds = pres?.Presentation?.SlideIdList?.Elements<DocumentFormat.OpenXml.Presentation.SlideId>();
        if (pres != null && slideIds != null)
        {
            foreach (var sid in slideIds)
            {
                var relId = sid.RelationshipId?.Value;
                if (string.IsNullOrEmpty(relId)) continue;
                if (pres.GetPartById(relId) is not SlidePart slidePart) continue;
                slideCount++;
                var texts = slidePart.Slide?.Descendants<DocumentFormat.OpenXml.Drawing.Text>()
                    .Select(t => t.Text?.Trim())
                    .Where(t => !string.IsNullOrEmpty(t)) ?? [];
                var block = string.Join(" ", texts);
                if (block.Length == 0) continue;
                if (AppendCapped(sb, $"--- 幻灯片 {slideCount} ---\n{block}\n"))
                {
                    truncated = true;
                    break;
                }
            }
        }
        return new(name, "PPT", sb.ToString().Trim(), truncated, slideCount);
    }

    private static ExtractedDocument ReadXlsx(string path, string name)
    {
        var sb = new StringBuilder();
        bool truncated = false;
        int sheetCount = 0;
        using var doc = SpreadsheetDocument.Open(path, isEditable: false);
        var wb = doc.WorkbookPart;
        var shared = wb?.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>()
            .Select(i => i.InnerText).ToArray() ?? [];
        var sheets = wb?.Workbook?.Sheets?.Elements<Sheet>();
        if (wb != null && sheets != null)
        {
            foreach (var sheet in sheets)
            {
                var relId = sheet.Id?.Value;
                if (string.IsNullOrEmpty(relId) || wb.GetPartById(relId) is not WorksheetPart ws) continue;
                sheetCount++;
                if (AppendCapped(sb, $"--- 工作表：{sheet.Name?.Value ?? $"Sheet{sheetCount}"} ---\n"))
                {
                    truncated = true;
                    break;
                }
                foreach (var row in ws.Worksheet?.Descendants<Row>() ?? [])
                {
                    var vals = row.Elements<Cell>().Select(c => ReadCell(c, shared)).ToArray();
                    if (vals.All(string.IsNullOrWhiteSpace)) continue;
                    if (AppendCapped(sb, string.Join("\t", vals) + "\n"))
                    {
                        truncated = true;
                        break;
                    }
                }
                if (truncated) break;
            }
        }
        return new(name, "Excel", sb.ToString().Trim(), truncated, sheetCount);
    }

    private static string ReadCell(Cell cell, string[] shared)
    {
        var raw = cell.CellValue?.Text ?? cell.InnerText ?? "";
        if (cell.DataType?.Value == CellValues.SharedString &&
            int.TryParse(raw, out int idx) && idx >= 0 && idx < shared.Length)
            return shared[idx];
        return raw.Trim();
    }

    private static ExtractedDocument ReadPlainText(string path, string name, string ext)
    {
        var content = File.ReadAllText(path, Encoding.UTF8);
        bool truncated = content.Length > MaxExtractedChars;
        if (truncated) content = content[..MaxExtractedChars] + "\n…（内容过长已截断）";
        int lines = content.Count(c => c == '\n') + 1;
        return new(name, ext.TrimStart('.').ToUpperInvariant(), content.Trim(), truncated, lines);
    }

    private static bool AppendCapped(StringBuilder sb, string chunk)
    {
        if (sb.Length + chunk.Length <= MaxExtractedChars)
        {
            sb.Append(chunk);
            return false;
        }
        int remain = Math.Max(0, MaxExtractedChars - sb.Length);
        if (remain > 0) sb.Append(chunk.AsSpan(0, Math.Min(remain, chunk.Length)));
        sb.Append("\n…（内容过长已截断）");
        return true;
    }
}
