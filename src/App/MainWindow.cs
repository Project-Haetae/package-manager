using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace HaetaePm.App
{
    sealed class MainWindow : Window
    {
        readonly AppPaths paths = Program.Paths;
        Catalog cat = new Catalog();
        List<ProjectState> projects = new List<ProjectState>();
        ProjectState current;

        readonly ListBox projectList = new ListBox { Background = Brushes.Transparent };
        readonly StackPanel installedPanel = new StackPanel { Spacing = 1 };
        readonly StackPanel availablePanel = new StackPanel { Spacing = 1 };
        readonly TextBlock projTitle = Ui.Text("", size: 20, bold: true);
        readonly TextBlock projPath = Ui.Text("", "sub");
        readonly TextBlock banner = Ui.Text("", fg: Ui.SevBrush(Haetae.Severity.Medium), wrap: true);
        readonly TextBlock status = Ui.Text("", "sub");
        readonly TextBox search = new TextBox { Watermark = "이름으로 찾기", Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        readonly Button refresh = Ui.Button("목록 새로 고침");
        readonly Button addProject = Ui.Button("프로젝트 추가…");
        bool busy;
        readonly Overlay overlay;

        public MainWindow()
        {
            Title = "Haetae 패키지 매니저 (실험)";
            overlay = new Overlay(() => ClientSize.Height);
            Width = 1180; Height = 760; MinWidth = 900; MinHeight = 520;

            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(18, 12) };
            var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            name.Children.Add(Ui.Text("Haetae 패키지 매니저", size: 16, bold: true));
            name.Children.Add(Ui.Text("실험", "sub"));
            top.Children.Add(name);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            tools.Children.Add(refresh);
            tools.Children.Add(addProject);
            Grid.SetColumn(tools, 1);
            top.Children.Add(tools);

            var right = new StackPanel { Spacing = 6, Margin = new Thickness(26, 18, 26, 26) };
            right.Children.Add(projTitle);
            right.Children.Add(projPath);
            right.Children.Add(banner);
            right.Children.Add(Section("설치된 패키지"));
            right.Children.Add(installedPanel);
            var addHead = Section("추가할 수 있는 패키지");
            right.Children.Add(addHead);
            right.Children.Add(search);
            right.Children.Add(availablePanel);

            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("280,*") };
            var left = new Border { Background = Ui.Panel, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = projectList };
            body.Children.Add(left);
            var scroll = new ScrollViewer { Content = right };
            Grid.SetColumn(scroll, 1);
            body.Children.Add(scroll);

            var dock = new DockPanel();
            var topBorder = new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = top };
            DockPanel.SetDock(topBorder, Dock.Top);
            dock.Children.Add(topBorder);
            var bottom = new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(18, 6), Child = status };
            DockPanel.SetDock(bottom, Dock.Bottom);
            dock.Children.Add(bottom);
            dock.Children.Add(body);
            var root = new Panel();
            root.Children.Add(dock);
            root.Children.Add(overlay.Layer);
            Content = root;

            projectList.SelectionChanged += (_, _) => { if (projectList.SelectedIndex >= 0 && projectList.SelectedIndex < projects.Count) Show(projects[projectList.SelectedIndex]); };
            search.TextChanged += (_, _) => FillAvailable();
            refresh.Click += async (_, _) => await RefreshListings();
            addProject.Click += async (_, _) => await AddProject();
            Opened += async (_, _) => await LoadAll();
        }

        static Control Section(string text)
        {
            var t = Ui.Text(text, "head");
            t.Margin = new Thickness(0, 18, 0, 4);
            return t;
        }

        void Status(string s) => Dispatcher.UIThread.Post(() => status.Text = s);

        void SetBusy(bool b)
        {
            busy = b;
            refresh.IsEnabled = addProject.IsEnabled = !b;
            if (current != null) Show(current);
        }

        async Task LoadAll(string keep = null)
        {
            Status("목록을 읽는 중…");
            var p = paths;
            var (c, ps) = await Task.Run(() =>
            {
                var catalog = Catalog.Load(p);
                var list = Projects.All(p).Select(ProjectState.Load).ToList();
                return (catalog, list);
            });
            cat = c;
            projects = ps;
            projectList.Items.Clear();
            foreach (var s in projects)
            {
                var item = new StackPanel { Spacing = 2, Margin = new Thickness(6, 4) };
                item.Children.Add(Ui.Text(s.Name, bold: true));
                item.Children.Add(Ui.Text(!s.Exists ? "폴더를 찾지 못함" : !s.IsVpm ? "VPM 프로젝트가 아님" : "Unity " + s.UnityVersion + "  ·  패키지 " + s.Installed.Count + "개", "sub"));
                projectList.Items.Add(new ListBoxItem { Content = item });
            }
            int idx = keep != null ? projects.FindIndex(x => string.Equals(x.Path, keep, StringComparison.OrdinalIgnoreCase)) : 0;
            if (projects.Count > 0) projectList.SelectedIndex = Math.Max(0, idx);
            else { current = null; projTitle.Text = "프로젝트가 없습니다"; projPath.Text = "VCC에 추가한 프로젝트가 여기에 나옵니다. '프로젝트 추가…'로 직접 추가할 수도 있습니다."; }
            var problems = cat.Repos.Count(r => r.Problems.Count > 0);
            Status("저장소 " + cat.Repos.Count + "개, 패키지 " + cat.Names.Count() + "개" + (problems > 0 ? "  ·  문제가 있는 저장소 " + problems + "개" : ""));
        }

        void Show(ProjectState p)
        {
            current = p;
            projTitle.Text = p.Name;
            projPath.Text = p.Path + (p.UnityVersion != null ? "   ·   Unity " + p.UnityVersion : "");
            bool open = p.Exists && p.UnityOpen();
            banner.Text = p.Problem ?? (open ? "Unity에서 이 프로젝트가 열려 있습니다. 설치하거나 지우려면 먼저 프로젝트를 닫으세요." : "");
            banner.IsVisible = banner.Text.Length > 0;

            installedPanel.Children.Clear();
            if (p.Installed.Count == 0) installedPanel.Children.Add(Ui.Text("설치된 VPM 패키지가 없습니다.", "sub"));
            foreach (var ip in p.Installed.Values.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase))
            {
                var latest = cat.Latest(ip.Name);
                bool update = latest != null && ip.Version != null && latest.Version > ip.Version && p.UnityAllows(latest.Unity);
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,180,Auto") };
                var names = new StackPanel { Spacing = 1 };
                names.Children.Add(Ui.Text(ip.Title, bold: true));
                names.Children.Add(Ui.Text(ip.Name + (ip.Direct ? "" : "   ·   다른 패키지에 필요해서 설치됨") + (latest == null ? "   ·   저장소 목록에 없음" : "") + (ip.MissingFolder ? "   ·   폴더가 없음" : ""), "sub"));
                g.Children.Add(names);
                var ver = Ui.Text((ip.Version?.ToString() ?? "?") + (update ? "  →  " + latest.Version : ""), fg: update ? Brush.Parse("#6EA8FE") : Ui.Sub);
                Grid.SetColumn(ver, 1);
                g.Children.Add(ver);
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                if (update)
                {
                    var b = Ui.Button("업데이트", true);
                    b.IsEnabled = !busy && !open;
                    var target = latest.Version;
                    b.Click += async (_, _) => await Install(ip.Name, target);
                    buttons.Children.Add(b);
                }
                var rm = Ui.Button("제거");
                rm.IsEnabled = !busy && !open;
                rm.Click += async (_, _) => await Remove(ip.Name, ip.Title);
                buttons.Children.Add(rm);
                Grid.SetColumn(buttons, 2);
                g.Children.Add(buttons);
                installedPanel.Children.Add(RowBorder(g));
            }
            FillAvailable();
        }

        void FillAvailable()
        {
            availablePanel.Children.Clear();
            var p = current;
            if (p == null) return;
            bool open = p.Exists && p.UnityOpen();
            var q = (search.Text ?? "").Trim();
            var rows = cat.Names.Where(n => !p.Installed.ContainsKey(n))
                .Select(n => cat.Latest(n) ?? cat.Versions(n).FirstOrDefault())
                .Where(v => v != null)
                .Where(v => q.Length == 0 || v.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || (v.DisplayName ?? "").Contains(q, StringComparison.OrdinalIgnoreCase))
                .OrderBy(v => v.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            foreach (var v in rows.Take(60))
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,180,Auto") };
                var names = new StackPanel { Spacing = 1 };
                names.Children.Add(Ui.Text(v.Title, bold: true));
                names.Children.Add(Ui.Text(v.Name + "   ·   " + v.Repo, "sub"));
                g.Children.Add(names);
                var ver = Ui.Text(v.Version.ToString(), "sub");
                Grid.SetColumn(ver, 1);
                g.Children.Add(ver);
                var b = Ui.Button("설치");
                b.IsEnabled = !busy && !open && p.Exists;
                var name = v.Name;
                b.Click += async (_, _) => await Install(name, null);
                Grid.SetColumn(b, 2);
                g.Children.Add(b);
                availablePanel.Children.Add(RowBorder(g));
            }
            if (rows.Count > 60) availablePanel.Children.Add(Ui.Text("외 " + (rows.Count - 60) + "개. 이름으로 찾아 보세요.", "sub"));
            if (rows.Count == 0) availablePanel.Children.Add(Ui.Text(q.Length > 0 ? "찾는 패키지가 없습니다." : "추가할 수 있는 패키지가 없습니다.", "sub"));
        }

        static Control RowBorder(Control c)
        {
            var b = new Border { Child = c };
            b.Classes.Add("row");
            return b;
        }

        async Task Install(string name, SemVer version)
        {
            var p = current;
            if (p == null || busy) return;
            var plan = Planner.ForInstall(cat, p, name, version);
            if (!plan.Ok)
            {
                await Dialogs.Message(overlay, "설치할 수 없습니다", plan.Errors.Count > 0 ? plan.Errors : new List<string> { "설치할 것이 없습니다." });
                return;
            }
            SetBusy(true);
            try
            {
                var o = new InstallOptions { Paths = paths, Progress = Status };
                var files = await Task.Run(() => Installer.Prepare(plan, o));
                Status("");
                var answer = await Dialogs.Review(overlay, plan, files);
                if (answer == 0) { Status("설치하지 않았습니다."); return; }
                o.AcceptHigh = answer == 2;
                var fresh = ProjectState.Load(p.Path);
                await Task.Run(() => Installer.Apply(fresh, plan, files, o));
                Status(string.Join(", ", plan.Steps.Select(s => s.Package.Title + " " + s.Package.Version)) + " 설치했습니다.");
            }
            catch (Exception e)
            {
                await Dialogs.Message(overlay, "설치하지 못했습니다", new[] { e.Message, "프로젝트는 설치 전 상태로 되돌렸습니다." });
                Status("설치하지 못했습니다.");
            }
            finally
            {
                busy = false;
                refresh.IsEnabled = addProject.IsEnabled = true;
                await LoadAll(p.Path);
            }
        }

        async Task Remove(string name, string title)
        {
            var p = current;
            if (p == null || busy) return;
            var plan = Planner.ForRemove(p, name);
            if (!plan.Ok) { await Dialogs.Message(overlay, "지울 수 없습니다", plan.Errors); return; }
            if (!await Dialogs.Confirm(overlay, title + "을(를) 지울까요?", "지운 패키지 폴더와 바뀌기 전 vpm-manifest.json은 백업 폴더에 보관합니다.\n" + paths.BackupsFolder, "지우기")) return;
            SetBusy(true);
            try
            {
                await Task.Run(() => Installer.Remove(ProjectState.Load(p.Path), plan, new InstallOptions { Paths = paths }));
                Status(title + "을(를) 지웠습니다.");
            }
            catch (Exception e)
            {
                await Dialogs.Message(overlay, "지우지 못했습니다", new[] { e.Message, "프로젝트는 원래 상태로 되돌렸습니다." });
            }
            finally
            {
                busy = false;
                refresh.IsEnabled = addProject.IsEnabled = true;
                await LoadAll(p.Path);
            }
        }

        async Task RefreshListings()
        {
            if (busy) return;
            SetBusy(true);
            try
            {
                var repos = cat.Repos.Where(r => !string.IsNullOrEmpty(r.Url)).ToList();
                await Task.Run(() => Listings.Refresh(paths, repos, Status));
            }
            finally
            {
                busy = false;
                refresh.IsEnabled = addProject.IsEnabled = true;
                await LoadAll(current?.Path);
            }
        }

        async Task AddProject()
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Unity 프로젝트 폴더 고르기", AllowMultiple = false });
            var folder = picked.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrEmpty(folder)) return;
            if (!ProjectState.Load(folder).Exists) { await Dialogs.Message(overlay, "Unity 프로젝트가 아닙니다", new[] { "Assets와 Packages 폴더가 있는 Unity 프로젝트 폴더를 고르세요." }); return; }
            Projects.Add(paths, folder);
            await LoadAll(folder);
        }
    }
}
