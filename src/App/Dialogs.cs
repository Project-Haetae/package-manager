using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
            Background = Brush.Parse("#2B2B2B"), BorderBrush = Brush.Parse("#454545"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            BoxShadow = BoxShadows.Parse("0 14 36 0 #70000000"),
            Padding = new Thickness(22, 18), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        readonly Func<double> height;
        TaskCompletionSource<int> tcs;
        TextBlock progressLine, stepLine;
        ProgressBar bar;
        Action cancel;
        Button cancelButton;

        /// <summary>height: the window's client height (the hidden layer has no size of its own until shown).</summary>
        public Overlay(Func<double> height) { this.height = height; layer.Children.Add(card); }
        public Control Layer => layer;
        /// <summary>A dialog waits for an answer (Esc cancels it); a progress card does not.</summary>
        public bool Asking => layer.IsVisible && tcs != null;
        /// <summary>A progress card that can be stopped (Esc or its 취소 button).</summary>
        public bool Cancelable => layer.IsVisible && tcs == null && cancel != null;

        /// <summary>footer: stays at the bottom of the card while the body scrolls, so the buttons are never out of sight.</summary>
        public Task<int> Show(Control body, double width = 520, Control footer = null)
        {
            tcs?.TrySetResult(0);
            tcs = new TaskCompletionSource<int>();
            cancel = null;
            Put(body, width, footer);
            return tcs.Task;
        }

        /// <summary>onCancel: offers 취소 (and Esc), for work that only reads, such as fetching and checking.</summary>
        public void Progress(string title, string note, Action onCancel = null)
        {
            tcs?.TrySetResult(0);
            tcs = null;
            var panel = new StackPanel { Spacing = 12 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            head.Children.Add(Ui.Logo(24, Ui.Ink, 6));
            head.Children.Add(Ui.Text(title, "head"));
            panel.Children.Add(head);
            bar = new ProgressBar { IsIndeterminate = true, Height = 3, MinHeight = 3, CornerRadius = new CornerRadius(2), Foreground = Ui.Good, Background = Ui.Line };
            panel.Children.Add(bar);
            var lines = new StackPanel { Spacing = 2 };
            stepLine = Ui.Text("", fg: Ui.Ink);
            stepLine.IsVisible = false;
            lines.Children.Add(stepLine);
            progressLine = Ui.Text("", "sub");
            lines.Children.Add(progressLine);
            panel.Children.Add(lines);
            panel.Children.Add(Ui.Text(note, "faint", wrap: true));
            cancel = onCancel;
            cancelButton = null;
            if (onCancel != null)
            {
                cancelButton = Ui.Button(L.T("취소"), "ghost small");
                cancelButton.HorizontalAlignment = HorizontalAlignment.Right;
                cancelButton.Click += (_, _) => CancelProgress();
                panel.Children.Add(cancelButton);
            }
            Put(panel, 440);
        }

        public void CancelProgress()
        {
            var c = cancel;
            if (c == null) return;
            cancel = null;
            if (cancelButton != null) { cancelButton.IsEnabled = false; cancelButton.Content = L.T("멈추는 중…"); }
            c();
        }

        public void ProgressLine(string s) { if (progressLine != null) progressLine.Text = s; }

        /// <summary>Package i of n (from 1), done this far (0..1) when its size is known.</summary>
        public void ProgressPart(int i, int n, double done)
        {
            if (bar == null) return;
            bar.IsIndeterminate = false;
            bar.Minimum = 0; bar.Maximum = Math.Max(1, n);
            bar.Value = Math.Max(0, i - 1) + Math.Clamp(done, 0, 1);
        }

        /// <summary>Several packages: the bar counts them, and fills within one as its download goes.</summary>
        public void ProgressStep(int i, int n, string what)
        {
            if (stepLine == null || bar == null) return;
            stepLine.IsVisible = true;
            stepLine.Text = (n > 1 ? i + " / " + n + "   " : "") + what;
            if (n > 1)
            {
                bar.IsIndeterminate = false;
                bar.Minimum = 0; bar.Maximum = n;
                bar.Value = i - 1 + 0.15;
            }
            progressLine.Text = "";
        }

        void Put(Control body, double width, Control footer = null)
        {
            card.Width = width;
            card.MaxHeight = Math.Max(240, height() - 80);
            var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
            if (footer == null) card.Child = scroll;
            else
            {
                var dock = new DockPanel();
                var foot = new Border { Child = footer, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 0), Margin = new Thickness(0, 12, 0, 0) };
                DockPanel.SetDock(foot, Dock.Bottom);
                dock.Children.Add(foot);
                dock.Children.Add(scroll);
                card.Child = dock;
            }
            // the dim fades in once, the card each time its content changes (progress → review)
            if (!layer.IsVisible) { layer.IsVisible = true; Motion.In(layer, 0, 140); }
            Motion.In(card, 8, 170);
            // keyboard focus goes into the card, so Enter can't press a button of the page underneath: the default button,
            // else the first ghost one (취소, the safe choice), else any
            Dispatcher.UIThread.Post(() =>
            {
                var buttons = card.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyEnabled).ToList();
                var pick = buttons.FirstOrDefault(b => b.IsDefault) ?? buttons.FirstOrDefault(b => b.Classes.Contains("ghost")) ?? buttons.FirstOrDefault();
                pick?.Focus();
            }, DispatcherPriority.Loaded);
        }

        public void Close(int result)
        {
            layer.IsVisible = false;
            card.Child = null;
            progressLine = null;
            stepLine = null;
            bar = null;
            cancel = null;
            cancelButton = null;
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
            var ok = Ui.Button(L.T("확인"), "primary");
            ok.IsDefault = true;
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
            var cancel = Ui.Button(L.T("취소"), "ghost");
            var ok = Ui.Button(okText, danger ? "ghost danger" : "primary");
            ok.IsDefault = !danger;   // Enter never deletes
            row.Children.Add(cancel);
            row.Children.Add(ok);
            panel.Children.Add(row);
            ok.Click += (_, _) => ov.Close(1);
            cancel.Click += (_, _) => ov.Close(0);
            return await ov.Show(panel) == 1;
        }

        /// <summary>
        /// What will be installed and what the check found, before anything is written. Result: 0 cancel, 1 install, 2 install and the 위험 box was ticked,
        /// 100 + i: leave out the package of files[i] (offered when more than one package was asked for, as in 모두 업데이트).
        /// 위험 needs the box ticked (except VRChat's own SDK files); a package that could not be fetched or checked cannot be installed at all.
        /// </summary>
        public static Task<int> Review(Overlay ov, Plan plan, List<Checked> files, List<string> legacyPicked = null)
        {
            legacyPicked?.Clear();
            var worst = files.Max(f => f.Verdict);
            bool anyError = files.Any(f => f.Error != null);
            bool consent = files.Any(f => f.NeedsConsent);
            var panel = new StackPanel { Spacing = 6 };

            // 위험 that is only VRChat's own SDK (listing hash checked): the chip keeps its grade, the rest of the card stays calm
            bool moved = plan.Moved.Count > 0;
            bool onlyOfficial = !anyError && !consent && !moved && worst >= Severity.High;
            var color = anyError ? Ui.SevBrush(Severity.High) : moved ? Ui.Warn : onlyOfficial ? Ui.Ink : worst >= Severity.Medium ? Ui.SevBrush(worst) : Ui.Good;
            panel.Children.Add(Ui.Text(anyError ? L.T("받거나 검사하지 못한 패키지가 있어 설치할 수 없습니다.")
                : moved ? L.T("패키지를 받는 저장소가 바뀌었습니다. 확인한 뒤에만 설치할 수 있습니다.")
                : consent ? L.T("위험 표시가 있습니다. 확인한 뒤에만 설치할 수 있습니다.")
                : onlyOfficial ? L.T("VRChat 공식 SDK입니다. SDK의 기능 특성상 위험으로 표시될 수 있습니다.")
                : worst == Severity.Medium ? L.T("확인이 필요한 패키지가 있습니다.")
                : L.T("알려진 위험 신호를 찾지 못했습니다."), size: 15, bold: true, fg: color, wrap: true));
            int local = files.Count(f => f.Step.Package.LocalFolder != null);
            panel.Children.Add(Ui.Text(local == 0 ? L.T("아직 프로젝트에는 아무것도 쓰지 않았습니다. 받은 파일은 메모리에서만 검사했습니다.")
                : local == files.Count ? L.T("아직 프로젝트에는 아무것도 쓰지 않았습니다. 내 컴퓨터의 폴더를 메모리에서 묶어서 검사했습니다.")
                : L.T("아직 프로젝트에는 아무것도 쓰지 않았습니다. 받은 파일과 내 컴퓨터의 폴더는 메모리에서만 검사했습니다."), "sub", wrap: true));

            var rows = new StackPanel { Spacing = 0 };
            var list = new Border { Margin = new Thickness(0, 10, 0, 6), BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 1), Child = rows };
            bool canLeave = files.Count(f => f.Step.Direct) > 1;
            for (int i = 0; i < files.Count; i++)
            {
                if (i > 0) rows.Children.Add(new Border { Height = 1, Background = Ui.Line });
                int at = i;
                rows.Children.Add(Row(files[i], canLeave && files[i].Step.Direct ? () => ov.Close(100 + at) : null));
            }
            panel.Children.Add(list);
            foreach (var m in plan.Moved) panel.Children.Add(Ui.Text("· " + m, fg: Ui.Warn, wrap: true));
            foreach (var n in plan.Notes) panel.Children.Add(Ui.Text("· " + n, "faint", wrap: true));

            // old files the packages ask to remove: ticked from the start (left in, they usually clash with the new package),
            // only safe paths are offered at all, and what goes is kept in the backup
            if (plan.Legacy.Count > 0 && legacyPicked != null)
            {
                var box = new StackPanel { Spacing = 4, Margin = new Thickness(0, 10, 0, 0) };
                box.Children.Add(Ui.Text(L.T("예전 파일 정리"), bold: true));
                box.Children.Add(Ui.Text(L.T("패키지가 설치할 때 지우라고 적어 둔 예전 파일입니다. 고른 것만 백업 폴더로 옮기고, '되돌리기'로 다시 돌아옵니다."), "sub", wrap: true));
                foreach (var item in plan.Legacy)
                {
                    var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                    line.Children.Add(Ui.Text(item.Path + (item.Folder ? "/" : "")));
                    line.Children.Add(Ui.Text(item.From, "faint"));
                    var tick = new CheckBox { Content = line, IsChecked = true };
                    var rel = item.Path;
                    if (!legacyPicked.Contains(rel)) legacyPicked.Add(rel);
                    tick.IsCheckedChanged += (_, _) => { if (tick.IsChecked == true) { if (!legacyPicked.Contains(rel)) legacyPicked.Add(rel); } else legacyPicked.Remove(rel); };
                    box.Children.Add(tick);
                }
                panel.Children.Add(box);
            }

            // the box and the buttons stay in sight however long the details get
            var footer = new DockPanel();
            CheckBox accept = null;
            if (!anyError && (consent || moved))
            {
                if (moved) panel.Children.Add(Ui.Text(L.T("저장소 주인이 패키지를 옮긴 것인지, 다른 저장소가 같은 이름을 쓰는 것인지 배포처의 공식 페이지에서 확인하세요."), "sub", wrap: true));
                if (consent) panel.Children.Add(Ui.Text(L.T("판단하기 어렵다면 '자세히 보기'에서 어떤 파일이 무엇을 하는지 코드와 함께 확인하고, 배포처가 공식 페이지인지도 확인하세요."), "sub", wrap: true));
                accept = new CheckBox
                {
                    Content = consent && moved ? L.T("위험 표시와 바뀐 저장소를 확인했고, 그래도 설치합니다") : moved ? L.T("바뀐 저장소를 확인했고, 그래도 설치합니다") : L.T("위험 표시를 확인했고, 그래도 설치합니다"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
            }

            var row = Buttons();
            row.Margin = new Thickness(0);
            var cancel = Ui.Button(L.T("취소"), "ghost");
            var install = Ui.Button(plan.Steps.Count > 1 ? L.T("패키지 ") + plan.Steps.Count + L.T("개 설치") : L.T("설치"), "primary");
            install.IsEnabled = !anyError && accept == null;
            install.IsDefault = install.IsEnabled;   // not when 위험 asks for the box: that stays a deliberate click
            if (accept != null) accept.IsCheckedChanged += (_, _) => install.IsEnabled = accept.IsChecked == true;
            row.Children.Add(cancel);
            row.Children.Add(install);
            DockPanel.SetDock(row, Dock.Right);
            footer.Children.Add(row);
            if (accept != null) footer.Children.Add(accept);
            cancel.Click += (_, _) => ov.Close(0);
            install.Click += (_, _) => ov.Close(accept?.IsChecked == true ? 2 : 1);
            return ov.Show(panel, 860, footer);
        }

        /// <summary>
        /// Everything the static check found, folded away behind one link (built when first opened): capabilities with
        /// what is normal and suspicious, then each file with its reasons and code. Enough to decide without Unity.
        /// </summary>
        static Control Flagged(ScanReport r, bool official)
        {
            int n = r.PackageFindings.Count(x => x.Severity >= Severity.Medium) + r.Items.Count(i => i.MaxSeverity >= Severity.Medium);
            int high = r.PackageFindings.Count(x => x.Severity >= Severity.High) + r.Items.Count(i => i.MaxSeverity >= Severity.High);
            var wrap = new StackPanel { Spacing = 4 };
            if (n == 0) return wrap;
            var holder = new Border { IsVisible = false, Margin = new Thickness(0, 6, 0, 4) };
            string label = L.T("자세히 보기: 위험·주의 ") + n + L.T("개") + (high > 0 ? L.T(" (위험 ") + high + ")" : "");
            var toggle = Ui.Button(label, "link");
            toggle.HorizontalAlignment = HorizontalAlignment.Left;
            toggle.Click += (_, _) =>
            {
                if (holder.Child == null) holder.Child = ReportView.Body(r, r.VpmName, official);
                holder.IsVisible = !holder.IsVisible;
                toggle.Content = holder.IsVisible ? L.T("접기") : label;
            };
            wrap.Children.Add(toggle);
            wrap.Children.Add(holder);
            return wrap;
        }
        /// <summary>
        /// For an update: what it adds compared with the installed version. A trusted package turned bad shows up here
        /// first, so new capabilities are named in their grade's colour; nothing new is one quiet line.
        /// </summary>
        static Control NewSince(Checked f)
        {
            if (f.ComparedWith == null || f.NewSince == null || f.Error != null) return null;
            var named = f.NewSince.Where(kv => Ui.Noun.ContainsKey(kv.Key)).ToList();
            if (named.Count == 0)
                return Ui.Text(f.ComparedWith + L.T("과(와) 비교: 새로 생긴 위험·주의 기능 없음"), "faint");
            var worst = named[0].Value;
            return Ui.Text(f.ComparedWith + L.T("에 없던 기능: ") + string.Join(", ", named.Select(kv => Ui.Noun[kv.Key] + " (" + Ui.SevWord(kv.Value) + ")")),
                fg: Ui.SevBrush(worst), wrap: true);
        }

        static Control Row(Checked f, Action leaveOut = null)
        {
            var pv = f.Step.Package;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 10) };

            var body = new StackPanel { Spacing = 3 };
            var title = new DockPanel();
            if (leaveOut != null)
            {
                var leave = Ui.Button(L.T("이번에는 빼기"), "link small");
                ToolTip.SetTip(leave, L.T("이 패키지는 이번에 설치하지 않고, 나머지만 다시 확인합니다."));
                leave.Click += (_, _) => leaveOut();
                DockPanel.SetDock(leave, Dock.Right);
                title.Children.Add(leave);
            }
            var names = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            names.Children.Add(Ui.Text(pv.Title, bold: true));
            names.Children.Add(Ui.Text(f.Step.Replaces?.MissingFolder == true ? L.T("빠진 것 다시 받기  ") + pv.Version : f.Step.Replaces?.Version != null ? f.Step.Replaces.Version + "  →  " + pv.Version : L.T("새로 설치  ") + pv.Version, "sub"));
            title.Children.Add(names);
            body.Children.Add(title);
            if (!string.IsNullOrEmpty(f.Step.Why) && f.Step.Why != L.T("선택한 패키지")) body.Children.Add(Ui.Text(f.Step.Why, "faint"));
            bool official = ReportView.Calm(f);
            if (official) body.Children.Add(ReportView.Source(f));
            body.Children.Add(f.Error != null
                ? Ui.Text(f.Error, fg: Ui.SevBrush(Severity.High), wrap: true)
                : Ui.Text(Ui.Headline(f.Report), fg: official ? Ui.Sub : f.Verdict >= Severity.Medium ? Ui.SevBrush(f.Verdict) : Ui.Sub, wrap: true));
            // where the file came from: the cache, or the listing's host in ASCII so a look-alike name can't pass
            if (f.Report != null && !official) body.Children.Add(ReportView.Source(f));
            var added = NewSince(f);
            if (added != null) body.Children.Add(added);

            if (f.Report != null) body.Children.Add(Flagged(f.Report, official));
            Grid.SetColumn(body, 1);
            g.Children.Add(body);

            // the chip first, as in Haetae's own lists
            var chip = f.Error != null ? Ui.Chip(L.T("오류"), Ui.SevBrush(Severity.High), Brushes.White) : Ui.Chip(f.Verdict);
            chip.VerticalAlignment = VerticalAlignment.Top;
            chip.Margin = new Thickness(0, 1, 10, 0);
            g.Children.Add(chip);
            return g;
        }
    }
}
