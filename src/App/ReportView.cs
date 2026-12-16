using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Haetae;

namespace HaetaePm.App
{
    /// <summary>
    /// What Haetae's static check found in one package, in full: the capabilities with what is normal and what is
    /// suspicious for each, then every 위험/주의 file with its reasons and the flagged lines of code. Installing a VPM
    /// package goes straight into the project, so this app is the last check before it: everything needed to decide
    /// has to be here, without opening Unity.
    /// </summary>
    static class ReportView
    {
        static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas, D2Coding, monospace");
        static readonly IBrush CodeBg = Brush.Parse("#1E1E1E");
        static readonly IBrush FlagBg = Brush.Parse("#4A2626");

        // Help to judge a capability, without changing its grade: [0] where normal tools use it, [1] what should raise
        // suspicion. Same words as Haetae's inspection window (HaetaeWindow.CatGuide); keep the two in step.
        static Dictionary<Category, string[]> Guide => new Dictionary<Category, string[]>
        {
            { Category.AutoRun,     new[] { L.T("메뉴 등록, 설정 초기화"), L.T("다른 프로그램 실행·통신·파일 삭제까지 함") } },
            { Category.Network,     new[] { L.T("업데이트 확인, 라이선스 인증"), L.T("알 수 없는 주소, 디스코드 웹훅, IP 주소로 직접 접속") } },
            { Category.Process,     new[] { L.T("라이선스 확인용 레지스트리 읽기"), L.T("cmd·PowerShell 실행, 시작 프로그램 변경") } },
            { Category.Native,      new[] { L.T("글꼴·이미지 처리 라이브러리"), L.T("기능과 관계없는 DLL, 비공식 배포처") } },
            { Category.DynamicCode, new[] { L.T("다른 도구와 연동하는 리플렉션"), L.T("숨긴 데이터를 풀어서 코드로 불러옴") } },
            { Category.FileSystem,  new[] { L.T("설정·캐시 저장, 사용자 폴더 위치 확인"), L.T("브라우저·디스코드 폴더 접근, 프로젝트 밖 파일 삭제") } },
            { Category.Obfuscation, new[] { L.T("이미지·글꼴 데이터를 코드에 넣어 둠"), L.T("코드나 DLL을 숨겨 둠") } },
            { Category.Credential,  new[] { L.T("VRChat SDK 자체"), L.T("SDK가 아닌 패키지가 토큰·쿠키에 접근") } },
            { Category.Overwrite,   new[] { L.T("같은 패키지의 업데이트"), L.T("SDK나 다른 패키지의 파일을 바꿈") } },
            { Category.Executable,  new[] { L.T("정상 패키지에서는 거의 없음"), L.T("확장자를 바꾼 실행 파일") } },
        };

        /// <summary>Checking only, nothing installed: the full report in a dialog with one button.</summary>
        public static Task Show(Overlay ov, Checked c)
        {
            var pv = c.Step.Package;
            var panel = new StackPanel { Spacing = 6 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            head.Children.Add(c.Error != null ? Ui.Chip(L.T("오류"), Ui.SevBrush(Severity.High), Brushes.White) : Ui.Chip(c.Verdict));
            head.Children.Add(Ui.Text(pv.Title + "  " + pv.Version, size: 15, bold: true));
            panel.Children.Add(head);
            panel.Children.Add(Ui.Text(L.T("검사만 했습니다. 프로젝트에는 아무것도 쓰지 않았고, 받은 파일은 메모리에서만 검사했습니다."), "sub", wrap: true));
            if (c.Error != null) panel.Children.Add(Ui.Text(c.Error, fg: Ui.SevBrush(Severity.High), wrap: true));
            if (c.Report != null)
            {
                panel.Children.Add(Ui.Text(Ui.Headline(c.Report), fg: c.Verdict >= Severity.Medium && !Calm(c) ? Ui.SevBrush(c.Verdict) : Ui.Sub, wrap: true));
                panel.Children.Add(Source(c));
                var body = Body(c.Report, pv.Name, Calm(c));
                body.Margin = new Thickness(0, 8, 0, 0);
                panel.Children.Add(body);
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var close = Ui.Button(L.T("닫기"), "primary");
            close.IsDefault = true;
            close.Click += (_, _) => ov.Close(0);
            row.Children.Add(close);
            return ov.Show(panel, 860, row);
        }

        /// <summary>VRChat's own SDK whose file is the one its listing names: shown calmly, the grade unchanged.</summary>
        public static bool Calm(Checked c) => c.TrustedOfficial && c.Verdict >= Severity.High;

        /// <summary>Where the file came from, and whether it is the very file the listing names.</summary>
        public static Control Source(Checked c)
        {
            var pv = c.Step.Package;
            var host = Ui.Host(pv.Zip);
            if (Calm(c)) return Ui.Text(L.T("✓ VRChat 공식 저장소   ·   목록의 해시와 같은 파일   ·   ") + host, "sub", Ui.Good);
            if (pv.LocalFolder != null)
            {
                var t = Ui.Text(L.T("내 컴퓨터의 폴더   ·   ") + pv.LocalFolder, "sub");
                t.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
                return t;
            }
            var from = c.Report.PackageFindings.FirstOrDefault(x => x.RuleId == "vcc.fetch.from");
            bool same = from != null && from.Title == L.T("목록의 해시와 같은 파일") && !c.Report.PackageFindings.Any(x => x.RuleId == "vcc.fetch.sha" || x.RuleId == "pm.pin");
            return Ui.Text((same ? "✓ " : "") + (from?.Title ?? "") + (host.Length > 0 ? "   ·   " + host : ""), "sub", same ? Ui.Good : null);
        }

        /// <summary>The capabilities, then the files. Every file folds open to its reasons and code.</summary>
        public static StackPanel Body(ScanReport r, string pkgName, bool official = false)
        {
            var root = new StackPanel { Spacing = 10 };

            // VRChat's own SDK, the very file its listing names: the grades stay as they are, with why they are there
            if (official)
                root.Children.Add(new Border
                {
                    BorderBrush = Ui.Good, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 4),
                    Child = Ui.Text(L.T("VRChat 공식 SDK입니다. 업로드와 로그인에 쓰는 통신, 네이티브 코드, 로그인 정보 같은 기능 때문에 위험으로 표시될 수 있습니다."), "sub", wrap: true),
                });

            // capabilities: the worst grade of each, and how many files have it
            var caps = new Dictionary<Category, (Severity worst, int files)>();
            foreach (var i in r.Items)
                foreach (var g in i.Findings.Where(f => f.Severity >= Severity.Medium && Ui.Noun.ContainsKey(f.Category)).GroupBy(f => f.Category))
                {
                    var s = g.Max(f => f.Severity);
                    caps[g.Key] = caps.TryGetValue(g.Key, out var cur) ? ((Severity)Math.Max((int)cur.worst, (int)s), cur.files + 1) : (s, 1);
                }
            if (caps.Count > 0)
            {
                var cs = new StackPanel { Spacing = 5 };
                cs.Children.Add(Ui.Text(L.T("하는 일"), "label"));
                foreach (var kv in caps.OrderByDescending(k => k.Value.worst).ThenByDescending(k => k.Value.files))
                {
                    var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
                    var chip = Ui.Chip(kv.Value.worst);
                    chip.VerticalAlignment = VerticalAlignment.Top;
                    chip.Margin = new Thickness(0, 1, 8, 0);
                    line.Children.Add(chip);
                    var col = new StackPanel { Spacing = 1 };
                    col.Children.Add(Ui.Text(Ui.Noun[kv.Key] + L.T("   ·   파일 ") + kv.Value.files + L.T("개"), fg: Ui.Ink));
                    string[] g;
                    if (Guide.TryGetValue(kv.Key, out g)) col.Children.Add(Ui.Text(L.T("정상: ") + g[0] + L.T("   ·   의심: ") + g[1], "faint", wrap: true));
                    Grid.SetColumn(col, 1);
                    line.Children.Add(col);
                    cs.Children.Add(line);
                }
                root.Children.Add(cs);
            }

            // package-level checks (name, hash, source)
            var top = r.PackageFindings.Where(x => x.Severity >= Severity.Medium).ToList();
            if (top.Count > 0)
            {
                var ps = new StackPanel { Spacing = 5 };
                ps.Children.Add(Ui.Text(L.T("패키지"), "label"));
                foreach (var x in top) ps.Children.Add(FindingLine(x));
                root.Children.Add(ps);
            }

            // files
            var items = r.Items.Where(i => i.MaxSeverity >= Severity.Medium).OrderByDescending(i => i.MaxSeverity).ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList();
            if (items.Count > 0)
            {
                var fs = new StackPanel { Spacing = 0 };
                fs.Children.Add(new Border { Child = Ui.Text(L.T("위험·주의 파일 ") + items.Count + L.T("개   (눌러서 이유와 코드 보기)"), "label"), Margin = new Thickness(0, 0, 0, 4) });
                const int max = 60;
                foreach (var i in items.Take(max)) fs.Children.Add(FileRow(i, pkgName));
                if (items.Count > max) fs.Children.Add(Ui.Text(L.T("외 ") + (items.Count - max) + L.T("개 파일"), "faint"));
                root.Children.Add(fs);
            }
            if (caps.Count == 0 && top.Count == 0 && items.Count == 0)
                root.Children.Add(Ui.Text(L.T("위험이나 주의로 표시된 파일이 없습니다."), "sub"));
            return root;
        }

        static Control FindingLine(Finding x)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var chip = Ui.Chip(x.Severity);
            chip.VerticalAlignment = VerticalAlignment.Top;
            chip.Margin = new Thickness(0, 1, 8, 0);
            g.Children.Add(chip);
            var col = new StackPanel { Spacing = 1 };
            col.Children.Add(Ui.Text(x.Title, fg: Ui.Ink, wrap: true));
            if (!string.IsNullOrEmpty(x.Detail)) col.Children.Add(Ui.Text(Visible(x.Detail), "sub", wrap: true));
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            return g;
        }

        /// <summary>A path inside the package, without the "Packages/(name)/" every file of it starts with.</summary>
        public static string Short(string path, string name)
        {
            var prefix = "Packages/" + name + "/";
            return !string.IsNullOrEmpty(name) && path != null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path.Substring(prefix.Length) : path;
        }

        static Control FileRow(PackageItem i, string pkgName)
        {
            var findings = i.Findings.Where(f => f.Severity >= Severity.Medium).OrderByDescending(f => f.Severity).ToList();
            var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 6) };
            var chip = Ui.Chip(i.MaxSeverity);
            chip.VerticalAlignment = VerticalAlignment.Top;
            chip.Margin = new Thickness(0, 1, 8, 0);
            head.Children.Add(chip);
            var col = new StackPanel { Spacing = 1 };
            col.Children.Add(Ui.Text(Visible(Short(i.Path, pkgName)), fg: Ui.Ink, wrap: true));
            col.Children.Add(Ui.Text(string.Join(", ", findings.Select(f => f.Title).Distinct().Take(3)) + (findings.Select(f => f.Title).Distinct().Count() > 3 ? L.T(" 외") : ""), "sub", wrap: true));
            Grid.SetColumn(col, 1);
            head.Children.Add(col);
            var mark = Ui.Text("⌄", fg: Ui.Faint, size: 13);
            mark.Margin = new Thickness(8, 0, 4, 0);
            Grid.SetColumn(mark, 2);
            head.Children.Add(mark);

            var detail = new StackPanel { Spacing = 8, Margin = new Thickness(44, 0, 0, 10), IsVisible = false };
            var button = Ui.Plain(head, Short(i.Path, pkgName) + L.T(" 자세히"));
            button.CornerRadius = new CornerRadius(0);
            button.Click += (_, _) =>
            {
                if (detail.Children.Count == 0) Fill(detail, i, findings);   // built on first open: a big package has many files
                detail.IsVisible = !detail.IsVisible;
                mark.Text = detail.IsVisible ? "⌃" : "⌄";
            };
            var wrap = new StackPanel();
            wrap.Children.Add(new Border { Height = 1, Background = Ui.Line });
            wrap.Children.Add(button);
            wrap.Children.Add(detail);
            return wrap;
        }

        static void Fill(StackPanel detail, PackageItem i, List<Finding> findings)
        {
            foreach (var f in findings.GroupBy(f => f.Title + "\n" + f.Detail).Select(g => g.First()))
            {
                var s = new StackPanel { Spacing = 1 };
                var where = f.Line > 0 ? "   " + f.Line + L.T("번째 줄") + (f.MoreLines.Count > 0 ? L.T(" 외 ") + f.MoreLines.Count + L.T("곳") : "") : "";
                s.Children.Add(Ui.Text(f.Title + where, fg: Ui.SevBrush(f.Severity), wrap: true));
                if (!string.IsNullOrEmpty(f.Detail)) s.Children.Add(Ui.Text(Visible(f.Detail), "sub", wrap: true));
                if (!string.IsNullOrEmpty(f.Snippet) && f.Line <= 0) s.Children.Add(CodeBlock(new[] { (0, Visible(f.Snippet), true) }));
                detail.Children.Add(s);
            }
            var code = Excerpt(i, findings);
            if (code != null) detail.Children.Add(code);
            else if (i.Kind == ItemKind.ManagedDll || i.Kind == ItemKind.NativeBinary || i.Kind == ItemKind.Executable)
                detail.Children.Add(Ui.Text(L.T("컴파일된 파일이라 코드는 보여 줄 수 없습니다. 위의 이유는 파일 안에서 찾은 호출과 문자열입니다."), "faint", wrap: true));
        }

        /// <summary>The flagged lines with two lines around each, as plain text (nothing in it is run or rendered).</summary>
        static Control Excerpt(PackageItem i, List<Finding> findings)
        {
            if (i.Kind != ItemKind.Script || i.Content == null) return null;
            var flagged = new SortedSet<int>();
            foreach (var f in findings) { if (f.Line > 0) flagged.Add(f.Line); foreach (var l in f.MoreLines) flagged.Add(l); }
            if (flagged.Count == 0) return null;
            var lines = ScriptAnalyzer.Decode(i.Content).Replace("\r\n", "\n").Split('\n');
            var holder = new StackPanel { Spacing = 4 };
            void Render(bool all)
            {
                const int few = 8;
                int cap = all ? 3000 : 60;   // rows of code; a huge file still can't freeze the window
                var show = new SortedSet<int>();
                foreach (var l in all ? flagged : flagged.Take(few))
                    for (int k = Math.Max(1, l - 2); k <= Math.Min(lines.Length, l + 2); k++) show.Add(k);
                var rows = new List<(int, string, bool)>();
                int prev = 0;
                foreach (var n in show.Take(cap))
                {
                    if (prev != 0 && n != prev + 1) rows.Add((-1, "…", false));
                    var t = lines[n - 1].TrimEnd();
                    if (t.Length > 220) t = t.Substring(0, 220) + " …";
                    rows.Add((n, Visible(t), flagged.Contains(n)));
                    prev = n;
                }
                if (show.Count > cap) rows.Add((-1, L.T("… 너무 길어 ") + cap + L.T("줄까지만 표시합니다"), false));
                if (!i.ContentComplete) rows.Add((-1, L.T("(파일이 커서 앞부분만 검사했습니다)"), false));
                holder.Children.Clear();
                holder.Children.Add(CodeBlock(rows));
                if (!all && flagged.Count > few)
                {
                    var more = Ui.Button(L.T("표시된 줄 모두 보기 (") + flagged.Count + L.T("곳, 지금 ") + few + L.T("곳)"), "link");
                    more.HorizontalAlignment = HorizontalAlignment.Left;
                    more.Click += (_, _) => Render(true);
                    holder.Children.Add(more);
                }
            }
            Render(false);
            return holder;
        }

        static Control CodeBlock(IEnumerable<(int line, string text, bool flagged)> rows)
        {
            var s = new StackPanel();
            foreach (var (line, text, flagged) in rows)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*"), Background = flagged ? FlagBg : Brushes.Transparent };
                g.Children.Add(new TextBlock { Text = line > 0 ? line.ToString() : "", FontFamily = Mono, FontSize = 12, Foreground = Ui.Faint, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 1, 10, 1) });
                var t = new TextBlock { Text = text, FontFamily = Mono, FontSize = 12, Foreground = flagged ? Ui.Ink : Brush.Parse("#BDBDBD"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 8, 1) };
                Grid.SetColumn(t, 1);
                g.Children.Add(t);
                s.Children.Add(g);
            }
            return new Border { Background = CodeBg, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(0, 6), Child = s };
        }

        /// <summary>
        /// Text from a package, made safe to read: characters that reorder or hide text (bidi controls, zero-width,
        /// other control characters) are shown as visible markers, so code can't look different from what it is.
        /// </summary>
        public static string Visible(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
            {
                bool hide = (ch < 0x20 && ch != '\n' && ch != '\t') || ch == 0x7F
                    || (ch >= 0x200B && ch <= 0x200F) || (ch >= 0x202A && ch <= 0x202E) || (ch >= 0x2060 && ch <= 0x2069) || ch == 0xFEFF
                    || ch == 0x061C || ch == 0x00AD;
                if (hide) sb.Append("⟦U+").Append(((int)ch).ToString("X4")).Append('⟧');
                else if (ch == '\t') sb.Append("    ");
                else sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
