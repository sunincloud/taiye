using System.Text.RegularExpressions;
using Avalonia.Controls.Documents;
using CSharpMath.SkiaSharp;
using SkiaSharp;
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

internal static class RichText
{
    internal static IEnumerable<Control> Blocks(string text)
    {
        var normalized=text.ReplaceLineEndings("\n").Replace(@"\[","$$").Replace(@"\]","$$").Replace(@"\(","$").Replace(@"\)","$");
        // A bold span can enclose both a label and a separate display equation.
        normalized=Regex.Replace(normalized,@"\*\*([^\r\n]*?)\*\*",m=>
        {
            var body=m.Groups[1].Value;
            if(!body.Contains('$')) return m.Value;
            var first=body.IndexOf('$');
            return first>0 ? "**"+body[..first]+"**"+body[first..] : body;
        });
        foreach(var part in Regex.Split(normalized,@"(```[\s\S]*?```|\$\$[\s\S]*?\$\$)"))
        {
            if(part.StartsWith("```") && part.Length>=6)
            {
                var code=part[3..^3];if(code.Contains('\n')) code=code[(code.IndexOf('\n')+1)..];
                var block=Plain(code.TrimEnd());block.FontFamily=new FontFamily("Consolas, DejaVu Sans Mono, monospace");
                var card=Card(block,12,Light);card.Padding=new(12);yield return card;
            }
            else if(part.StartsWith("$$") && part.Length>=4) yield return Formula(part[2..^2].Trim(),21)??(Control)Plain(part);
            else foreach(var raw in part.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
            {
                var line=Regex.Replace(raw,@"^[-*] ","• ");
                var title=Regex.IsMatch(line,@"^#{1,6} ");
                var paragraph=Plain(null);
                if(title) {line=line.TrimStart('#',' ');paragraph.FontSize=17;paragraph.FontWeight=FontWeight.SemiBold;}
                var chunks=Regex.Split(line,@"(\*\*.+?\*\*|`[^`]+`|\$[^$]+\$)");
                if(chunks.Length==1) paragraph.Text=line;
                else foreach(var s in chunks.Where(x=>x.Length>0))
                {
                    var run=new Run(s);
                    if(s.StartsWith("**") && s.Length>4) {run.Text=s[2..^2];run.FontWeight=FontWeight.SemiBold;}
                    else if(s.StartsWith('`') && s.Length>2) {run.Text=s[1..^1];run.Background=Light;}
                    else if(s.StartsWith('$') && s.EndsWith('$') && s.Length>2 && Formula(s[1..^1],16) is Image math)
                    {paragraph.Inlines!.Add(new InlineUIContainer(math) {BaselineAlignment=BaselineAlignment.Center});continue;}
                    paragraph.Inlines!.Add(run);
                }
                yield return paragraph;
            }
        }
    }
    private static SelectableTextBlock Plain(string? s)=>new() {Text=s,Foreground=Ink,TextWrapping=TextWrapping.Wrap,FontSize=15,LineHeight=26};
    private static Image? Formula(string latex,int size)
    {
        if(latex.Length is 0 or >600) return null;
        try
        {
            // This renderer lacks boxed; preserve the grouped expression.
            latex=latex.Replace(@"\boxed{","{");
            var painter=new MathPainter { LaTeX=latex,FontSize=size*2,TextColor=new SKColor(32,33,38) };
            var rect=painter.Measure();
            if(painter.ErrorMessage!=null || rect.Width is <=0 or >4800 || rect.Height is <=0 or >1200) return null;
            using var stream=painter.DrawAsStream();
            if(stream==null) return null;
            var image=new Bitmap(stream);
            return new Image {Source=image,Width=image.PixelSize.Width/2d,Height=image.PixelSize.Height/2d,MaxWidth=350,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left};
        }
        catch {return null;}
    }
}
