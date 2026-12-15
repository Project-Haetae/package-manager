using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Haetae;

namespace HaetaePm.App
{
    /// <summary>
    /// Dialogs drawn inside the main window over a dimmed background (no separate windows: those were laid out at the
    /// wrong scale when the screens differ, and one window is simpler anyway).
    /// </summary>
    sealed class Overlay
    {
        readonly Grid layer = new Grid { Background = Brush.Parse("#A0101010"), IsVisible = false };
        readonly Border card = new Border
        {
            Background = Brush.Parse("#2B2B2B"), BorderBrush = Brush.Parse("#4A4A4A"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(22, 18), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        readonly Func<double> height;
        TaskCompletionSource<int> tcs;
        TextBlock progressLine;

        /// <summary>height: the window's client height (the hidden layer has no size of its own until shown).</summary>
        public Overlay(Func<double> height) { this.height = height; layer.Children.Add(card); }
        public Control Layer => layer;
        /// <summary>A dialog waits for an answer (Esc cancels it); a progress card does not.</summary>
        public bool Asking => layer.IsVisible && tcs != null;

        public Task<int> Show(Control body, double width = 520)
        {
            tcs?.TrySetResult(0);
            tcs = new TaskCompletionSource<int>();
            Put(body, width);
            return tcs.Task;
        }

        public void Progress(string title, string note)
        {
            tcs?.TrySetResult(0);
            tcs = null;
            var panel = new StackPanel { Spacing = 12 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            head.Children.Add(Ui.Logo(24, Ui.Ink, 6));
            head.Children.Add(Ui.Text(title, "head"));
            panel.Children.Add(head);
            panel.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 3, MinHeight = 3, CornerRadius = new CornerRadius(0), Foreground = Ui.Good, Background = Ui.Line });
            progressLine = Ui.Text("", "sub");
            panel.Children.Add(progressLine);
            panel.Children.Add(Ui.Text(note, "faint", wrap: true));
            Put(panel, 440);
        }

        public void ProgressLine(string s) { if (progressLine != null) progressLine.Text = s; }

        void Put(Control body, double width)
        {
            card.Width = width;
            card.MaxHeight = Math.Max(240, height() - 80);
            card.Child = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
            layer.IsVisible = true;
        }

        public void Close(int result)
        {
            layer.IsVisible = false;
            card.Child = null;
            progressLine = null;
            var t = tcs;
            tcs = null;
            t?.TrySetResult(result);
        }
    }

    static class Dialogs
    {
        static StackPanel Buttons() => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };

        public static Task Message(Overlay ov, string title, IEnumerable<string> lines)
        {
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(Ui.Text(title, "head", wrap: true));
            foreach (var l in lines) panel.Children.Add(Ui.Text(l, fg: Ui.Sub, wrap: true));
            var row = Buttons();
            var ok = Ui.Button("확인", "primary");
            row.Children.Add(ok);
            panel.Children.Add(row);
            ok.Click += (_, _) => ov.Close(1);
            return ov.Show(panel);
        }

        public static async Task<bool> Confirm(Overlay ov, string title, string text, string okText, bool danger = false)
        {
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(Ui.Text(title, "head", wrap: true));
            panel.Children.Add(Ui.Text(text, fg: Ui.Sub, wrap: true));
            var row = Buttons();
            var cancel = Ui.Button("취소", "ghost");
            var ok = Ui.Button(okText, danger ? "ghost danger" : "primary");
            row.Children.Add(cancel);
            row.Children.Add(ok);
            panel.Children.Add(row);
            ok.Click += (_, _) => ov.Close(1);
            cancel.Click += (_, _) => ov.Close(0);
            return await ov.Show(panel) == 1;
        }

        /// <summary>
        /// What will be installed and what the check found, before anything is written. Result: 0 cancel, 1 install, 2 install and the 위험 box was ticked.
        /// 위험 needs the box ticked (except VRChat's own SDK files); a package that could not be fetched or checked cannot be installed at all.
        /// </summary>
        public static Task<int> Review(Overlay ov, Plan plan, List<Checked> files)
        {
            var worst = files.Max(f => f.Verdict);
            bool anyError = files.Any(f => f.Error != null);
            bool consent = files.Any(f => f.NeedsConsent);
            var panel = new StackPanel { Spacing = 6 };

            // 위험 that is only VRChat's own SDK (listing hash checked): the chip keeps its grade, the rest of the card stays calm
            bool onlyOfficial = !anyError && !consent && worst >= Severity.High;
            var color = anyError ? Ui.SevBrush(Severity.High) : onlyOfficial ? Ui.Ink : worst >= Severity.Medium ? Ui.SevBrush(worst) : Ui.Good;
            panel.Children.Add(Ui.Text(anyError ? "받거나 검사하지 못한 패키지가 있어 설치할 수 없습니다."
                : consent ? "위험 표시가 있습니다. 확인한 뒤에만 설치할 수 있습니다."
                : onlyOfficial ? "VRChat 공식 SDK입니다. 위험 등급 기능은 SDK가 원래 쓰는 것입니다."
                : worst == Severity.Medium ? "확인이 필요한 패키지가 있습니다."
                : "알려진 위험 신호를 찾지 못했습니다.", size: 15, bold: true, fg: color, wrap: true));
            panel.Children.Add(Ui.Text("아직 프로젝트에는 아무것도 쓰지 않았습니다. 받은 파일은 메모리에서만 검사했습니다.", "sub", wrap: true));

            var rows = new StackPanel { Spacing = 0 };
            var list = new Border { Margin = new Thickness(0, 10, 0, 6), BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 1), Child = rows };
            for (int i = 0; i < files.Count; i++)
            {
                if (i > 0) rows.Children.Add(new Border { Height = 1, Background = Ui.Line });
                rows.Children.Add(Row(files[i]));
            }
            panel.Children.Add(list);
            foreach (var n in plan.Notes) panel.Children.Add(Ui.Text("· " + n, "faint", wrap: true));

            CheckBox accept = null;
            if (!anyError && consent)
            {
                panel.Children.Add(Ui.Text("판단하기 어렵다면, 배포처가 공식 페이지인지 확인하고 Haetae의 '받아서 검사'와 '실행해 보기'로 자세히 확인하세요.", "sub", wrap: true));
                accept = new CheckBox { Content = "위험 표시를 확인했고, 그래도 설치합니다", Margin = new Thickness(0, 6, 0, 0) };
                panel.Children.Add(accept);
            }

            var row = Buttons();
            var cancel = Ui.Button("취소", "ghost");
            var install = Ui.Button(plan.Steps.Count > 1 ? "패키지 " + plan.Steps.Count + "개 설치" : "설치", "primary");
            install.IsEnabled = !anyError && accept == null;
            if (accept != null) accept.IsCheckedChanged += (_, _) => install.IsEnabled = accept.IsChecked == true;
            row.Children.Add(cancel);
            row.Children.Add(install);
            panel.Children.Add(row);
            cancel.Click += (_, _) => ov.Close(0);
            install.Click += (_, _) => ov.Close(accept?.IsChecked == true ? 2 : 1);
            return ov.Show(panel, 700);
        }

        /// <summary>
        /// Which files (and package-level checks) made the grade, folded away behind one link: the same 위험·주의 list
        /// Haetae shows, so the decision can be made here without opening Unity.
        /// </summary>
        static Control Flagged(ScanReport r)
        {
            var top = r.PackageFindings.Where(x => x.Severity >= Severity.Medium).ToList();
            var items = r.Items.Where(i => i.MaxSeverity >= Severity.Medium).OrderByDescending(i => i.MaxSeverity).ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList();
            int n = top.Count + items.Count;
            var wrap = new StackPanel { Spacing = 4 };
            if (n == 0) return wrap;

            var list = new StackPanel { Spacing = 6, IsVisible = false, Margin = new Thickness(0, 4, 0, 2) };
            foreach (var x in top) list.Children.Add(Line(x.Severity, "패키지", new[] { x }));
            const int max = 30;
            foreach (var i in items.Take(max))
                list.Children.Add(Line(i.MaxSeverity, Short(i.Path, r.VpmName), i.Findings.Where(x => x.Severity >= Severity.Medium).OrderByDescending(x => x.Severity)));
            if (items.Count > max) list.Children.Add(Ui.Text("외 " + (items.Count - max) + "개 파일", "faint"));

            int high = top.Count(x => x.Severity >= Severity.High) + items.Count(i => i.MaxSeverity >= Severity.High);
            string label = "위험·주의 " + n + "개 보기" + (high > 0 ? " (위험 " + high + ")" : "");
            var toggle = Ui.Button(label, "link");
            toggle.HorizontalAlignment = HorizontalAlignment.Left;
            toggle.Click += (_, _) =>
            {
                list.IsVisible = !list.IsVisible;
                toggle.Content = list.IsVisible ? "접기" : label;
            };
            wrap.Children.Add(toggle);
            wrap.Children.Add(list);
            return wrap;
        }

        /// <summary>A path inside the package, without the "Packages/(name)/" every file of it starts with.</summary>
        static string Short(string path, string name)
        {
            var prefix = "Packages/" + name + "/";
            return !string.IsNullOrEmpty(name) && path != null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path.Substring(prefix.Length) : path;
        }

        static Control Line(Severity s, string where, IEnumerable<Finding> findings)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var chip = Ui.Chip(s);
            chip.VerticalAlignment = VerticalAlignment.Top;
            chip.Margin = new Thickness(0, 1, 8, 0);
            g.Children.Add(chip);
            var col = new StackPanel { Spacing = 1 };
            col.Children.Add(Ui.Text(where, fg: Ui.Ink, size: 12, wrap: true));
            foreach (var x in findings.GroupBy(x => x.Title).Select(gr => gr.First()).Take(4))
            {
                var t = Ui.Text(x.Title + (x.Line > 0 ? "  (" + x.Line + "번째 줄" + (x.MoreLines.Count > 0 ? " 외 " + x.MoreLines.Count + "곳" : "") + ")" : ""), "sub", wrap: true);
                if (!string.IsNullOrEmpty(x.Detail)) ToolTip.SetTip(t, x.Detail);
                col.Children.Add(t);
            }
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            return g;
        }

        static Control Row(Checked f)
        {
            var pv = f.Step.Package;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 10) };

            var body = new StackPanel { Spacing = 3 };
            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            title.Children.Add(Ui.Text(pv.Title, bold: true));
            title.Children.Add(Ui.Text(f.Step.Replaces?.Version != null ? f.Step.Replaces.Version + "  →  " + pv.Version : "새로 설치  " + pv.Version, "sub"));
            body.Children.Add(title);
            if (!string.IsNullOrEmpty(f.Step.Why) && f.Step.Why != "선택한 패키지") body.Children.Add(Ui.Text(f.Step.Why, "faint"));
            bool official = f.TrustedOfficial && f.Verdict >= Severity.High;
            if (official)
                body.Children.Add(Ui.Text("✓ VRChat 공식 저장소   ·   목록의 해시와 같은 파일   ·   " + Ui.Host(pv.Zip), "sub", Ui.Good));
            body.Children.Add(f.Error != null
                ? Ui.Text(f.Error, fg: Ui.SevBrush(Severity.High), wrap: true)
                : Ui.Text(Ui.Headline(f.Report), fg: official ? Ui.Sub : f.Verdict >= Severity.Medium ? Ui.SevBrush(f.Verdict) : Ui.Sub, wrap: true));
            if (f.Report != null && !official)
            {
                // where the file came from: the cache, or the listing's host in ASCII so a look-alike name can't pass
                var from = f.Report.PackageFindings.FirstOrDefault(x => x.RuleId == "vcc.fetch.from");
                var host = Ui.Host(pv.Zip);
                bool same = from != null && from.Title == "목록의 해시와 같은 파일" && !f.Report.PackageFindings.Any(x => x.RuleId == "vcc.fetch.sha" || x.RuleId == "pm.pin");
                body.Children.Add(Ui.Text((same ? "✓ " : "") + (from?.Title ?? "") + (host.Length > 0 ? "   ·   " + host : ""), "sub", same ? Ui.Good : null));
            }

            if (f.Report != null) body.Children.Add(Flagged(f.Report));
            Grid.SetColumn(body, 1);
            g.Children.Add(body);

            // the chip first, as in Haetae's own lists
            var chip = f.Error != null ? Ui.Chip("오류", Ui.SevBrush(Severity.High), Brushes.White) : Ui.Chip(f.Verdict);
            chip.VerticalAlignment = VerticalAlignment.Top;
            chip.Margin = new Thickness(0, 1, 10, 0);
            g.Children.Add(chip);
            return g;
        }
    }
}
