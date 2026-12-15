using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Haetae;

namespace HaetaePm.App
{
    /// <summary>Small helpers for building the screens in code.</summary>
    static class Ui
    {
        public static readonly IBrush Ink = Brush.Parse("#E6E8EA");
        public static readonly IBrush Sub = Brush.Parse("#8D949C");
        public static readonly IBrush Line = Brush.Parse("#33383E");
        public static readonly IBrush Panel = Brush.Parse("#181A1D");
        public static readonly IBrush Good = Brush.Parse("#4CB782");

        public static IBrush SevBrush(Severity s) => s switch
        {
            Severity.High => Brush.Parse("#E5534B"),
            Severity.Medium => Brush.Parse("#E0A030"),
            Severity.Low => Brush.Parse("#6B727B"),
            _ => Good,
        };

        public static string SevWord(Severity s) => s switch
        {
            Severity.High => "위험",
            Severity.Medium => "주의",
            Severity.Low => "참고",
            _ => "이상 없음",
        };

        public static TextBlock Text(string s, string cls = null, IBrush fg = null, double size = 0, bool bold = false, bool wrap = false)
        {
            var t = new TextBlock { Text = s, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            if (cls != null) t.Classes.Add(cls);
            if (fg != null) t.Foreground = fg;
            if (size > 0) t.FontSize = size;
            if (bold) t.FontWeight = FontWeight.Bold;
            return t;
        }

        public static Border Chip(Severity s) => new Border
        {
            Background = SevBrush(s), CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = SevWord(s), FontSize = 11, FontWeight = FontWeight.Bold, Foreground = s == Severity.Info ? Brushes.Black : Brushes.White },
        };

        public static Button Button(string text, bool primary = false)
        {
            var b = new Button { Content = text, Padding = new Thickness(12, 4), VerticalAlignment = VerticalAlignment.Center };
            if (primary) b.Classes.Add("primary");
            return b;
        }

        // What a capability is, in a few words (same words as Haetae's summary).
        static readonly Dictionary<Category, string> Noun = new Dictionary<Category, string>
        {
            { Category.AutoRun, "가져오자마자 실행" }, { Category.Network, "인터넷 통신" }, { Category.Process, "다른 프로그램·레지스트리" },
            { Category.Native, "네이티브 코드" }, { Category.DynamicCode, "실행 중에 불러오는 코드" }, { Category.FileSystem, "프로젝트 밖 파일" },
            { Category.Obfuscation, "숨긴 데이터" }, { Category.Credential, "로그인 정보" }, { Category.Overwrite, "덮어쓰기" }, { Category.Executable, "실행 파일" },
        };

        /// <summary>One line on what a checked package does: package-level problems first, then the capabilities at its worst severity.</summary>
        public static string Headline(ScanReport r)
        {
            var worst = r.Overall;
            if (worst <= Severity.Low) return "알려진 위험 신호를 찾지 못했습니다.";
            var top = r.PackageFindings.Where(f => f.Severity == worst).Select(f => f.Title).ToList();
            var cats = r.Items.SelectMany(i => i.Findings).Where(f => f.Severity == worst && Noun.ContainsKey(f.Category)).Select(f => Noun[f.Category]).Distinct().ToList();
            var parts = top.Concat(cats).ToList();
            var lead = worst == Severity.High ? "위험할 수 있는 기능: " : "확인이 필요한 기능: ";
            if (top.Count > 0 && cats.Count == 0) lead = "";
            return lead + string.Join(", ", parts.Take(4)) + (parts.Count > 4 ? " 외 " + (parts.Count - 4) + "가지" : "");
        }
    }
}
