using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Haetae;

namespace HaetaePm.App
{
    /// <summary>Colours and small building blocks for the screens, built in code.</summary>
    static class Ui
    {
        // Haetae's own dark palette (same values as the inspection window in Unity)
        public static readonly IBrush Bg = Brush.Parse("#262626");
        public static readonly IBrush Side = Brush.Parse("#1E1E1E");
        public static readonly IBrush Line = Brush.Parse("#3A3A3A");
        public static readonly IBrush Ink = Brush.Parse("#E8E8E8");
        public static readonly IBrush Sub = Brush.Parse("#9A9A9A");
        public static readonly IBrush Faint = Brush.Parse("#6E6E6E");
        public static readonly IBrush Shade = Brush.Parse("#2F2F2F");
        public static readonly IBrush Selected = Brush.Parse("#2D3A33");
        public static readonly IBrush Good = Brush.Parse("#43C383");
        public static readonly IBrush Warn = Brush.Parse("#F2AE3D");
        public static readonly IBrush WarnSoft = Brush.Parse("#3A3122");

        public static IBrush SevBrush(Severity s) => s switch
        {
            Severity.High => Brush.Parse("#F06A6A"),
            Severity.Medium => Warn,
            Severity.Low => Brush.Parse("#5F6670"),
            _ => Good,
        };

        public static string SevWord(Severity s) => s switch
        {
            Severity.High => L.T("위험"),
            Severity.Medium => L.T("주의"),
            Severity.Low => L.T("참고"),
            _ => L.T("이상 없음"),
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

        public static Button Button(string text, string cls = null)
        {
            var b = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center };
            if (cls != null) foreach (var c in cls.Split(' ')) b.Classes.Add(c);
            return b;
        }

        /// <summary>A flat button around any content, with a name screen readers can say.</summary>
        public static Button Plain(Control content, string name, string cls = null)
        {
            var b = new Button { Content = content };
            b.Classes.Add("plain");
            if (cls != null) foreach (var c in cls.Split(' ')) b.Classes.Add(c);
            Avalonia.Automation.AutomationProperties.SetName(b, name);
            return b;
        }

        /// <summary>Haetae's severity chip: a small block with the word, corner radius 3.</summary>
        public static Border Chip(Severity s) => Chip(SevWord(s), SevBrush(s), s == Severity.Info ? Brushes.Black : Brushes.White);

        public static Border Chip(string text, IBrush bg, IBrush fg) => new Border
        {
            Background = bg, CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = fg },
        };

        /// <summary>The Project Haetae mark (same paths as the editor and the README).</summary>
        public static Control Logo(double size, IBrush brush, double stroke = 5)
        {
            var canvas = new Canvas { Width = 100, Height = 100 };
            foreach (var p in Haetae.Logo.Figure)
                canvas.Children.Add(new Path { Data = Geometry.Parse(p), Stroke = brush, StrokeThickness = stroke, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round });
            return new Viewbox { Width = size, Height = size, Child = canvas, VerticalAlignment = VerticalAlignment.Center };
        }

        public static string Ago(DateTime? utc)
        {
            if (utc == null) return L.T("알 수 없음");
            var d = DateTime.UtcNow - utc.Value;
            if (d.TotalMinutes < 2) return L.T("방금");
            if (d.TotalHours < 1) return (int)d.TotalMinutes + L.T("분 전");
            if (d.TotalDays < 1) return (int)d.TotalHours + L.T("시간 전");
            if (d.TotalDays < 60) return (int)d.TotalDays + L.T("일 전");
            return utc.Value.ToLocalTime().ToString("yyyy-MM-dd");
        }

        public static string Host(string url)
        {
            Uri u;
            return Uri.TryCreate(url ?? "", UriKind.Absolute, out u) ? u.IdnHost : "";
        }

        // What a capability is, in a few words (same words as Haetae's summary).
        public static Dictionary<Category, string> Noun => new Dictionary<Category, string>
        {
            { Category.AutoRun, L.T("가져오자마자 실행") }, { Category.Network, L.T("인터넷 통신") }, { Category.Process, L.T("다른 프로그램·레지스트리") },
            { Category.Native, L.T("네이티브 코드") }, { Category.DynamicCode, L.T("실행 중에 불러오는 코드") }, { Category.FileSystem, L.T("프로젝트 밖 파일") },
            { Category.Obfuscation, L.T("숨긴 데이터") }, { Category.Credential, L.T("로그인 정보") }, { Category.Overwrite, L.T("덮어쓰기") }, { Category.Executable, L.T("실행 파일") },
        };

        /// <summary>One line on what a checked package does: package-level problems first, then the capabilities at its worst severity.</summary>
        public static string Headline(ScanReport r)
        {
            var worst = r.Overall;
            if (worst <= Severity.Low) return L.T("알려진 위험 신호를 찾지 못했습니다.");
            var top = r.PackageFindings.Where(f => f.Severity == worst).Select(f => f.Title).ToList();
            var cats = r.Items.SelectMany(i => i.Findings).Where(f => f.Severity == worst && Noun.ContainsKey(f.Category)).Select(f => Noun[f.Category]).Distinct().ToList();
            var parts = top.Concat(cats).ToList();
            var lead = worst == Severity.High ? L.T("위험할 수 있는 기능: ") : L.T("확인이 필요한 기능: ");
            if (top.Count > 0 && cats.Count == 0) lead = "";
            return lead + string.Join(", ", parts.Take(4)) + (parts.Count > 4 ? L.T(" 외 ") + (parts.Count - 4) + L.T("가지") : "");
        }
    }
}
