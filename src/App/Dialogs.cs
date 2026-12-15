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
        readonly Grid layer = new Grid { Background = Brush.Parse("#B0101214"), IsVisible = false };
        readonly Border card = new Border
        {
            Background = Brush.Parse("#24272B"), BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(24, 20), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        TaskCompletionSource<int> tcs;
        readonly Func<double> height;

        /// <summary>height: the window's client height (the hidden layer has no size of its own until shown).</summary>
        public Overlay(Func<double> height) { this.height = height; layer.Children.Add(card); }
        public Control Layer => layer;

        public Task<int> Show(Control body, double width = 560)
        {
            tcs?.TrySetResult(0);
            tcs = new TaskCompletionSource<int>();
            card.Width = width;
            card.MaxHeight = Math.Max(240, height() - 60);
            card.Child = new ScrollViewer { Content = body };
            layer.IsVisible = true;
            return tcs.Task;
        }

        public void Close(int result)
        {
            layer.IsVisible = false;
            card.Child = null;
            tcs?.TrySetResult(result);
        }
    }

    static class Dialogs
    {
        static StackPanel Buttons() => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };

        public static Task Message(Overlay ov, string title, IEnumerable<string> lines)
        {
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(Ui.Text(title, "head", wrap: true));
            foreach (var l in lines) panel.Children.Add(Ui.Text(l, wrap: true));
            var row = Buttons();
            var ok = Ui.Button("확인", true);
            row.Children.Add(ok);
            panel.Children.Add(row);
            ok.Click += (_, _) => ov.Close(1);
            return ov.Show(panel);
        }

        public static async Task<bool> Confirm(Overlay ov, string title, string text, string okText)
        {
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(Ui.Text(title, "head", wrap: true));
            panel.Children.Add(Ui.Text(text, wrap: true));
            var row = Buttons();
            var cancel = Ui.Button("취소");
            var ok = Ui.Button(okText, true);
            row.Children.Add(cancel);
            row.Children.Add(ok);
            panel.Children.Add(row);
            ok.Click += (_, _) => ov.Close(1);
            cancel.Click += (_, _) => ov.Close(0);
            return await ov.Show(panel) == 1;
        }

        /// <summary>
        /// What will be installed and what the check found, before anything is written. Result: 0 cancel, 1 install, 2 install and the 위험 box was ticked.
        /// 위험 needs the box ticked; a package that could not be fetched or checked cannot be installed at all.
        /// </summary>
        public static Task<int> Review(Overlay ov, Plan plan, List<Checked> files)
        {
            var worst = files.Max(f => f.Verdict);
            bool anyError = files.Any(f => f.Error != null);
            bool consent = files.Any(f => f.NeedsConsent);
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(Ui.Text(anyError ? "받거나 검사하지 못한 패키지가 있어 설치할 수 없습니다."
                : consent ? "위험 표시가 있습니다. 확인한 뒤에만 설치할 수 있습니다."
                : worst >= Severity.High ? "위험 표시가 있습니다. VRChat 공식 SDK가 원래 쓰는 기능입니다."
                : worst == Severity.Medium ? "확인이 필요한 패키지가 있습니다."
                : "검사에서 알려진 위험 신호를 찾지 못했습니다.", "head", anyError ? Ui.SevBrush(Severity.High) : worst >= Severity.Medium ? Ui.SevBrush(worst) : Ui.Good, wrap: true));
            panel.Children.Add(Ui.Text("아직 프로젝트에는 아무것도 쓰지 않았습니다. 받은 파일은 메모리에서만 검사했습니다.", "sub", wrap: true));

            var list = new StackPanel { Spacing = 2, Margin = new Thickness(0, 6, 0, 4) };
            foreach (var f in files) list.Children.Add(Row(f));
            panel.Children.Add(list);
            foreach (var n in plan.Notes) panel.Children.Add(Ui.Text("· " + n, "sub", wrap: true));

            CheckBox accept = null;
            if (!anyError && consent)
            {
                panel.Children.Add(Ui.Text("판단하기 어렵다면, 배포처가 공식 페이지인지 확인하고 Haetae의 '받아서 검사'와 '실행해 보기'로 자세히 확인하세요.", "sub", wrap: true));
                accept = new CheckBox { Content = "위험 표시를 확인했고, 그래도 설치합니다", Margin = new Thickness(0, 4, 0, 0) };
                panel.Children.Add(accept);
            }

            var row = Buttons();
            var cancel = Ui.Button("취소");
            var install = Ui.Button(plan.Steps.Count > 1 ? "패키지 " + plan.Steps.Count + "개 설치" : "설치", true);
            install.IsEnabled = !anyError && accept == null;
            if (accept != null) accept.IsCheckedChanged += (_, _) => install.IsEnabled = accept.IsChecked == true;
            row.Children.Add(cancel);
            row.Children.Add(install);
            panel.Children.Add(row);
            cancel.Click += (_, _) => ov.Close(0);
            install.Click += (_, _) => ov.Close(accept?.IsChecked == true ? 2 : 1);
            return ov.Show(panel, 720);
        }

        static Control Row(Checked f)
        {
            var pv = f.Step.Package;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
            var chip = f.Error != null
                ? new Border { Background = Ui.SevBrush(Severity.High), CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = "오류", FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Brushes.White } }
                : Ui.Chip(f.Verdict);
            chip.Margin = new Thickness(0, 0, 10, 0);
            g.Children.Add(chip);
            var change = f.Step.Replaces?.Version != null ? f.Step.Replaces.Version + " → " + pv.Version : "새로 설치 " + pv.Version;
            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            title.Children.Add(Ui.Text(pv.Title, bold: true));
            title.Children.Add(Ui.Text(change, "sub"));
            if (!string.IsNullOrEmpty(f.Step.Why) && f.Step.Why != "선택한 패키지") title.Children.Add(Ui.Text("(" + f.Step.Why + ")", "sub"));
            Grid.SetColumn(title, 1);
            g.Children.Add(title);
            var repo = Ui.Text(pv.Repo?.ToString() ?? "", "sub");
            Grid.SetColumn(repo, 2);
            g.Children.Add(repo);

            var line = f.Error != null ? Ui.Text(f.Error, fg: Ui.SevBrush(Severity.High), wrap: true)
                : Ui.Text(Ui.Headline(f.Report), fg: f.Verdict >= Severity.Medium ? Ui.SevBrush(f.Verdict) : Ui.Sub, wrap: true);
            line.Margin = new Thickness(0, 3, 0, 0);
            Grid.SetRow(line, 1); Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, 2);
            g.Children.Add(line);

            if (f.TrustedOfficial && f.Verdict >= Severity.High)
            {
                var why = Ui.Text("VRChat 공식 저장소의 파일입니다(목록의 해시와 같음). 위 기능은 SDK가 원래 쓰는 것이라 확인 체크는 받지 않습니다.", "sub", wrap: true);
                why.Margin = new Thickness(0, 2, 0, 0);
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Grid.SetRow(why, 3); Grid.SetColumn(why, 1); Grid.SetColumnSpan(why, 2);
                g.Children.Add(why);
            }
            if (f.Report != null)
            {
                // where the file came from: the cache, or the listing's host in ASCII so a look-alike name can't pass
                var from = f.Report.PackageFindings.FirstOrDefault(x => x.RuleId == "vcc.fetch.from");
                string host = "";
                Uri u;
                if (Uri.TryCreate(pv.Zip ?? "", UriKind.Absolute, out u)) host = u.IdnHost;
                bool same = from != null && from.Title == "목록의 해시와 같은 파일" && !f.Report.PackageFindings.Any(x => x.RuleId == "vcc.fetch.sha" || x.RuleId == "pm.pin");
                var src = Ui.Text((same ? "✓ " : "") + (from?.Title ?? "") + (host.Length > 0 ? "   ·   " + host : ""), "sub", same ? Ui.Good : null);
                src.Margin = new Thickness(0, 2, 0, 0);
                Grid.SetRow(src, 2); Grid.SetColumn(src, 1); Grid.SetColumnSpan(src, 2);
                g.Children.Add(src);
            }
            var b = new Border { Child = g };
            b.Classes.Add("row");
            return b;
        }
    }
}
