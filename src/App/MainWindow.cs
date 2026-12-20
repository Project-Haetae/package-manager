using System;
using Haetae;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace HaetaePm.App
{
    sealed class MainWindow : Window
    {
        enum Page { Installed, Add, Repos, Settings }

        readonly AppPaths paths = Program.Paths;
        Catalog cat = new Catalog();
        List<ProjectState> projects = new List<ProjectState>();
        ProjectState current;
        Page page = Page.Installed;
        string expanded;          // the package row showing its details
        readonly HashSet<string> picked = new HashSet<string>(StringComparer.Ordinal);   // installed packages ticked for removal
        // package name → the repository (Key) the user picked for it, when several offer it; for this run of the app only
        readonly Dictionary<string, string> provider = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The repository the user picked for this name, while it still offers it; null: none picked.</summary>
        string Picked(string name) => provider.TryGetValue(name, out var k) && cat.Providers(name).Any(r => r.Key == k) ? k : null;

        /// <summary>The versions this app offers for a name: from the picked repository, else as an install would take them.</summary>
        IReadOnlyList<PackageVersion> Offered(string name) => cat.Candidates(name, Picked(name));
        int addShown = 40;        // how many search results are shown
        bool busy, loaded;

        readonly Overlay overlay;
        readonly StackPanel sideProjects = new StackPanel { Spacing = 2 };
        readonly Button reposNav = Ui.Plain(null, L.T("저장소"));
        readonly Button settingsNav = Ui.Plain(null, L.T("설정"));
        readonly Button updateLink = Ui.Button("", "link small");
        readonly Border main = new Border();
        readonly StackPanel list = new StackPanel();
        readonly TextBlock resultCount = Ui.Text("", "faint");
        readonly TextBox search = new TextBox { Watermark = L.T("패키지 이름이나 제작자로 찾기  (Ctrl+F)"), Classes = { "search" } };
        readonly TextBlock status = Ui.Text("", "sub");
        readonly TextBlock info = Ui.Text("", "faint");

        public MainWindow()
        {
            Title = L.T("Haetae 패키지 매니저");
            Width = 1240; Height = 800; MinWidth = 960; MinHeight = 560;
            try { Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://HaetaePm/Assets/haetae.ico"))); } catch (Exception) { }
            overlay = new Overlay(() => ClientSize.Height);
            // Japanese text in a Japanese font first (Malgun Gothic has kana but not every kanji form)
            if (L.Japanese) FontFamily = new FontFamily("Yu Gothic UI, Meiryo UI, Malgun Gothic, Segoe UI");

            // sidebar: brand, projects, repositories
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(16, 16, 16, 18) };
            brand.Children.Add(Ui.Logo(26, Ui.Ink, 5.5));
            var names = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(Ui.Text(L.T("Haetae 패키지 매니저"), bold: true));
            names.Children.Add(Ui.Text(L.T("실험 기능"), "faint"));
            brand.Children.Add(names);

            var projHead = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(16, 0, 12, 4) };
            projHead.Children.Add(Ui.Text(L.T("프로젝트"), "label"));
            var add = Ui.Button(L.T("+ 추가"), "link");
            add.Click += async (_, _) => await ChooseAdd();
            ToolTip.SetTip(add, L.T("새 프로젝트를 만들거나, 있는 프로젝트를 추가합니다"));
            Grid.SetColumn(add, 1);
            projHead.Children.Add(add);

            var sideScroll = new ScrollViewer { Content = sideProjects };
            reposNav.Click += (_, _) => { page = Page.Repos; RenderAll(); };
            settingsNav.Click += (_, _) => { page = Page.Settings; RenderAll(); };

            var side = new DockPanel { Background = Ui.Side };
            var brandButton = Ui.Plain(brand, L.T("이 앱에 대해"));
            ToolTip.SetTip(brandButton, L.T("이 앱에 대해"));
            brandButton.Click += async (_, _) => await Intro();
            DockPanel.SetDock(brandButton, Dock.Top); side.Children.Add(brandButton);
            DockPanel.SetDock(projHead, Dock.Top); side.Children.Add(projHead);
            var sideFoot = new StackPanel();
            updateLink.IsVisible = false;
            updateLink.Margin = new Thickness(12, 0, 12, 6);
            updateLink.Click += (_, _) => OpenReleasePage();
            sideFoot.Children.Add(updateLink);
            sideFoot.Children.Add(new Border { Height = 1, Background = Ui.Line });
            sideFoot.Children.Add(reposNav);
            sideFoot.Children.Add(settingsNav);
            sideFoot.Children.Add(LanguageRow());
            DockPanel.SetDock(sideFoot, Dock.Bottom); side.Children.Add(sideFoot);
            side.Children.Add(sideScroll);

            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("240,*") };
            body.Children.Add(new Border { Child = side, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 1, 0) });
            Grid.SetColumn(main, 1);
            body.Children.Add(main);
            main.Child = EmptyPage();

            var dockAll = new DockPanel();
            // left: what just happened; right: what the lists are, and how old (updates are only as new as the lists)
            var barGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            barGrid.Children.Add(status);
            Grid.SetColumn(info, 1);
            barGrid.Children.Add(info);
            var bar = new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 5), Background = Ui.Side, Child = barGrid };
            DockPanel.SetDock(bar, Dock.Bottom);
            dockAll.Children.Add(bar);
            dockAll.Children.Add(body);
            var root = new Panel();
            root.Children.Add(dockAll);
            root.Children.Add(overlay.Layer);
            Content = root;

            search.TextChanged += (_, _) => { addShown = 40; expanded = null; if (page == Page.Add) FillList(); };
            KeyDown += OnKey;
            Opened += async (_, _) =>
            {
                await LoadAll();
                _ = CheckAppUpdate();
                // the first start explains what this app does and doesn't; a mark in our folder keeps it to once
                var seen = Path.Combine(paths.DataFolder, "intro-seen.txt");
                if (!File.Exists(seen))
                {
                    try { Directory.CreateDirectory(paths.DataFolder); File.WriteAllText(seen, DateTime.UtcNow.ToString("o")); } catch (Exception) { }
                    await Intro();
                }
            };
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && overlay.Asking) { overlay.Close(0); e.Handled = true; }
            else if (e.Key == Key.Escape && overlay.Cancelable) { overlay.CancelProgress(); e.Handled = true; }
            else if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !overlay.Asking && current != null)
            {
                if (page != Page.Add) { page = Page.Add; expanded = null; RenderAll(); }
                search.Focus(); search.SelectAll(); e.Handled = true;
            }
        }

        // ---------------------------------------------------------------- data

        async Task LoadAll(string keep = null)
        {
            var p = paths;
            var (c, ps) = await Task.Run(() =>
            {
                var cl = Catalog.Load(p);
                var pl = Projects.All(p).Select(ProjectState.Load).ToList();
                cl.Origins.Infer(cl, pl);
                return (cl, pl);
            });
            cat = c;
            projects = ps;
            loaded = true;
            Info();
            keep ??= current?.Path;
            current = projects.FirstOrDefault(x => string.Equals(x.Path, keep, StringComparison.OrdinalIgnoreCase)) ?? projects.FirstOrDefault();
            RenderAll();
            await Watch();
        }

        /// <summary>A repository's list changed in a way worth a look since it was last seen (new versions alone pass quietly).</summary>
        async Task Watch()
        {
            if (busy || overlay.Asking || watchClosed) return;
            List<RepoChange> changes;
            try { changes = await Task.Run(() => ListingWatch.Changes(paths, cat)); } catch (Exception) { return; }
            if (changes.Count == 0 || busy || overlay.Asking) return;
            string Few(List<string> l) => string.Join(", ", l.Take(8)) + (l.Count > 8 ? L.T(" 외 ") + (l.Count - 8) + L.T("개") : "");

            var panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(Ui.Text(L.T("저장소 목록이 바뀌었습니다"), "head"));
            panel.Children.Add(Ui.Text(L.T("마지막으로 확인한 뒤 바뀐 것 중 살펴볼 만한 것입니다. 새 버전이 올라온 것만으로는 알리지 않습니다."), "sub", wrap: true));
            foreach (var c in changes)
            {
                var box = new StackPanel { Spacing = 3, Margin = new Thickness(0, 8, 0, 0) };
                box.Children.Add(Ui.Text(c.Repo.ToString(), bold: true));
                if (c.Rewritten.Count > 0)
                {
                    box.Children.Add(Ui.Text(L.T("같은 버전인데 파일, 주소 또는 의존성이 바뀌었습니다: ") + Few(c.Rewritten), fg: Ui.SevBrush(Severity.High), wrap: true));
                    box.Children.Add(Ui.Text(L.T("배포한 쪽이 이미 낸 버전을 고쳐 다시 올렸거나, 저장소나 그 주소가 남의 손에 넘어갔을 수 있습니다. 전에 설치한 버전이 다른 파일로 오면 설치할 때 위험으로 표시합니다."), "faint", wrap: true));
                }
                if (c.SameName.Count > 0)
                {
                    box.Children.Add(Ui.Text(L.T("다른 저장소에 이미 있는 이름이 새로 올라왔습니다: ") + Few(c.SameName), fg: Ui.Warn, wrap: true));
                    box.Children.Add(Ui.Text(L.T("이미 설치한 패키지는 처음 받은 저장소에서 계속 받습니다."), "faint", wrap: true));
                }
                if (c.Gone.Count > 0) box.Children.Add(Ui.Text(L.T("목록에서 빠진 버전: ") + Few(c.Gone), "sub", wrap: true));
                panel.Children.Add(box);
            }
            panel.Children.Add(Ui.Text(L.T("닫으면 다음에 앱을 열 때 다시 알립니다."), "faint", wrap: true));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            var later = Ui.Button(L.T("닫기"), "ghost");
            var ok = Ui.Button(L.T("확인했습니다"), "primary");
            later.Click += (_, _) => overlay.Close(0);
            ok.Click += (_, _) => overlay.Close(1);
            row.Children.Add(later);
            row.Children.Add(ok);
            if (await overlay.Show(panel, 680, row) == 1) ListingWatch.Accept(paths, cat, changes.Select(c => c.Repo));
            else watchClosed = true;   // not again until the app is opened again
        }
        bool watchClosed;

        /// <summary>
        /// Opens the project in the Unity editor of exactly its version, as Unity Hub installed it. Packages the manifest
        /// lacks are fetched here first: opened as is, VRChat's resolver in the editor would fetch them unchecked.
        /// </summary>
        async Task OpenInUnity()
        {
            var p = current;
            if (p == null || busy || !p.Exists) return;
            if (p.UnityOpen()) { Toast(L.T("Unity에서 이미 열려 있습니다.")); return; }
            var missing = Planner.Missing(p);
            if (missing.Count > 0 && !await Dialogs.Confirm(overlay, L.T("빠진 패키지가 있습니다"),
                    L.T("이대로 열면 Unity 안의 VRChat SDK가 빠진 패키지를 검사 없이 받아 올 수 있습니다. 먼저 '빠진 패키지 받기'로 검사한 뒤 받는 것을 권합니다."),
                    L.T("그래도 열기"), danger: true))
                return;
            var editors = await Task.Run(() => UnityEditors.All(paths));
            var ed = UnityEditors.For(p.UnityVersion, editors);
            if (ed == null)
            {
                var have = editors.Select(e => e.Version).Distinct().OrderBy(v => v, StringComparer.Ordinal).ToList();
                await Dialogs.Message(overlay, L.T("이 버전의 Unity가 없습니다"), new[]
                {
                    L.T("이 프로젝트는 Unity ") + (p.UnityVersion ?? "?") + L.T("로 만들어졌는데, Unity Hub에 그 버전이 설치되어 있지 않습니다. 다른 버전으로 열면 프로젝트가 변환될 수 있어서 열지 않았습니다."),
                    have.Count > 0 ? L.T("설치된 버전: ") + string.Join(", ", have) : L.T("Unity Hub로 설치한 에디터를 찾지 못했습니다."),
                    L.T("Unity Hub에서 이 버전을 설치한 뒤 다시 누르세요."),
                });
                return;
            }
            var why = await Task.Run(() => UnityEditors.SignatureProblem(ed.Exe));
            if (why != null)
            {
                await Dialogs.Message(overlay, L.T("Unity를 열지 않았습니다"), new[] { why, ed.Exe, L.T("Unity Hub에서 이 버전을 다시 설치해 보세요.") });
                return;
            }
            try
            {
                UnityEditors.Open(ed, p.Path);
                Toast(L.T("Unity ") + ed.Version + L.T("로 여는 중입니다."));
            }
            catch (Exception e) { await Dialogs.Message(overlay, L.T("Unity를 열지 못했습니다"), new[] { e.Message }); }
        }

        /// <summary>Installed packages with a newer stable version that this project's Unity allows.</summary>
        List<(InstalledPackage have, PackageVersion latest)> Updates(ProjectState p)
        {
            var l = new List<(InstalledPackage, PackageVersion)>();
            foreach (var ip in p.Installed.Values)
            {
                if (ip.Version == null) continue;
                var latest = Offered(ip.Name).FirstOrDefault(v => !v.Version.IsPrerelease && p.UnityAllows(v.Unity));
                if (latest != null && latest.Version > ip.Version) l.Add((ip, latest));
            }
            return l;
        }

        // ---------------------------------------------------------------- sidebar

        void RenderAll()
        {
            RenderSide();
            main.Child = page == Page.Repos ? ReposPage() : page == Page.Settings ? SettingsPage() : current == null ? EmptyPage() : ProjectPage();
            // a different page or project eases in; re-renders of the same one stay put
            var shown = page + "|" + current?.Path;
            if (shown != lastShown) { lastShown = shown; Motion.In(main.Child, 6, 180); }
        }
        string lastShown;

        void RenderSide()
        {
            sideProjects.Children.Clear();
            foreach (var p in projects)
            {
                bool sel = page != Page.Repos && page != Page.Settings && p == current;
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                // a thin green edge marks the open project
                var edge = new Border { Child = g, BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = sel ? Ui.Good : Brush.Parse("#0043C383"), Padding = new Thickness(13, 8, 16, 8) };
                edge.Classes.Add("accent");
                var item = Ui.Plain(edge, p.Name, sel ? "selected" : null);
                var col = new StackPanel { Spacing = 2 };
                col.Children.Add(Ui.Text(p.Name, bold: true, fg: sel ? Ui.Ink : Brush.Parse("#D0D0D0")));
                col.Children.Add(Ui.Text(!p.Exists ? L.T("폴더를 찾지 못함") : !p.IsVpm ? L.T("VPM 프로젝트가 아님") : "Unity " + ShortUnity(p.UnityVersion) + L.T("  ·  패키지 ") + p.Installed.Count, "faint"));
                g.Children.Add(col);
                int ups = p.Exists ? Updates(p).Count : 0;
                if (ups > 0)
                {
                    var badge = Ui.Text("↑" + ups, fg: Ui.Good, size: 12, bold: true);
                    ToolTip.SetTip(badge, L.T("업데이트 ") + ups + L.T("개"));
                    Grid.SetColumn(badge, 1);
                    g.Children.Add(badge);
                }
                var target = p;
                item.Click += (_, _) =>
                {
                    if (current != target) { expanded = null; search.Text = ""; picked.Clear(); }
                    current = target;
                    if (page == Page.Repos || page == Page.Settings) page = Page.Installed;
                    RenderAll();
                };
                sideProjects.Children.Add(item);
            }
            if (projects.Count == 0 && loaded)
                sideProjects.Children.Add(new Border { Padding = new Thickness(12, 6), Child = Ui.Text(L.T("VCC에 추가한 프로젝트가 여기에 나옵니다."), "faint", wrap: true) });

            var rg = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(16, 10) };
            rg.Children.Add(Ui.Text(L.T("저장소"), bold: true, fg: page == Page.Repos ? Ui.Ink : Brush.Parse("#D0D0D0")));
            int problems = cat.Repos.Count(r => r.Problems.Count > 0);
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            if (problems > 0) right.Children.Add(Ui.Text(L.T("문제 ") + problems, fg: Ui.Warn, size: 12));
            right.Children.Add(Ui.Text(cat.Repos.Count.ToString(), "faint"));
            Grid.SetColumn(right, 2);
            rg.Children.Add(right);
            reposNav.Content = rg;
            reposNav.Classes.Set("selected", page == Page.Repos);
            settingsNav.Content = new Border { Margin = new Thickness(16, 10), Child = Ui.Text(L.T("설정"), bold: true, fg: page == Page.Settings ? Ui.Ink : Brush.Parse("#D0D0D0")) };
            settingsNav.Classes.Set("selected", page == Page.Settings);
        }

        static string ShortUnity(string v)
        {
            if (string.IsNullOrEmpty(v)) return "?";
            var p = v.Split('.');
            return p.Length >= 2 ? p[0] + "." + p[1] : v;
        }

        // ---------------------------------------------------------------- pages

        Control EmptyPage()
        {
            var s = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420 };
            var logo = Ui.Logo(72, Ui.Faint, 4);
            logo.HorizontalAlignment = HorizontalAlignment.Center;
            s.Children.Add(logo);
            s.Children.Add(new TextBlock { Text = loaded ? L.T("프로젝트가 없습니다") : L.T("불러오는 중…"), FontSize = 18, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center });
            if (loaded)
            {
                s.Children.Add(new TextBlock { Text = L.T("VCC에 추가한 Unity 프로젝트가 자동으로 나옵니다. 새로 만들거나, 다른 프로젝트를 직접 추가할 수도 있습니다."), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Ui.Sub });
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
                var mk = Ui.Button(L.T("새 프로젝트 만들기"), "primary");
                mk.Click += async (_, _) => await CreateProject();
                var b = Ui.Button(L.T("프로젝트 추가…"), "ghost");
                b.Click += async (_, _) => await AddProject();
                row.Children.Add(mk);
                row.Children.Add(b);
                s.Children.Add(row);
            }
            return s;
        }

        Control ProjectPage()
        {
            var p = current;
            bool open = p.Exists && p.UnityOpen();
            var ups = Updates(p);

            var head = new StackPanel { Spacing = 4, Margin = new Thickness(24, 20, 24, 0) };
            head.Children.Add(Ui.Text(p.Name, size: 20, bold: true));
            var pathRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            if (p.UnityVersion != null) pathRow.Children.Add(Ui.Text("Unity " + p.UnityVersion, "sub"));
            pathRow.Children.Add(Ui.Text(p.Path, "faint"));
            if (p.Exists)
            {
                var openFolder = Ui.Button(L.T("폴더 열기"), "link");
                openFolder.Click += (_, _) => OpenFolder(p.Path);
                pathRow.Children.Add(openFolder);
                var backup = Ui.Button(L.T("백업 만들기"), "link");
                backup.IsEnabled = !busy;
                backup.Click += async (_, _) => await BackupProject(p);
                pathRow.Children.Add(backup);
            }
            var hide = Ui.Button(L.T("목록에서 빼기"), "link");
            hide.IsEnabled = !busy;
            hide.Click += async (_, _) => await HideProject(p);
            pathRow.Children.Add(hide);
            head.Children.Add(pathRow);

            if (p.Problem != null)
                head.Children.Add(new Border
                {
                    Background = Ui.WarnSoft, BorderBrush = Ui.Warn, BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(12, 8), Margin = new Thickness(0, 10, 0, 0),
                    Child = Ui.Text(p.Problem, fg: Ui.Warn, wrap: true),
                });
            else if (open)
                // not a warning: changes still go ahead, and one that meets a file Unity holds is put back whole
                head.Children.Add(new Border
                {
                    Background = Ui.Shade, BorderBrush = Ui.Line, BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(12, 8), Margin = new Thickness(0, 10, 0, 0),
                    Child = Ui.Text(L.T("Unity에서 이 프로젝트가 열려 있습니다. 바꾼 뒤 Unity 창으로 돌아가면 다시 불러옵니다."), "sub", wrap: true),
                });

            // packages the manifest asks for but the folder lacks (a project from git, a deleted folder)
            var missing = p.Exists && p.Problem == null ? Planner.Missing(p) : null;
            if (missing != null && missing.Count > 0)
            {
                var bar = new DockPanel();
                var get = Ui.Button(L.T("빠진 패키지 받기"), "primary small");
                get.IsEnabled = !busy;
                get.VerticalAlignment = VerticalAlignment.Center;
                get.Margin = new Thickness(12, 0, 0, 0);
                get.Click += async (_, _) => await Install(Planner.Missing(current), L.T("빠진 패키지 받기: "));
                DockPanel.SetDock(get, Dock.Right);
                bar.Children.Add(get);
                var words = new StackPanel { Spacing = 2 };
                words.Children.Add(Ui.Text(L.T("vpm-manifest.json에 적혀 있지만 폴더가 없는 패키지가 ") + missing.Count + L.T("개 있습니다."), fg: Ui.Warn, bold: true, wrap: true));
                words.Children.Add(Ui.Text(string.Join(", ", missing.Select(m => (cat.Versions(m.Key).FirstOrDefault()?.Title ?? m.Key) + (m.Value != null ? " " + m.Value : "")))
                    + L.T(" · 적힌 버전 그대로 받고, 설치 전에 검사합니다."), "sub", wrap: true));
                bar.Children.Add(words);
                head.Children.Add(new Border
                {
                    Background = Ui.WarnSoft, BorderBrush = Ui.Warn, BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(12, 8), Margin = new Thickness(0, 10, 0, 0), Child = bar,
                });
            }

            // tabs, with the actions for the tab on the right
            var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(0, 16, 0, 0) };
            tabs.Children.Add(Tab(L.T("설치됨"), p.Installed.Count, Page.Installed, 0));
            tabs.Children.Add(Tab(L.T("추가하기"), -1, Page.Add, 1));
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, 0, 0) };
            if (p.Exists && p.UnityVersion != null)
            {
                var unity = Ui.Button(L.T("Unity로 열기"), "ghost small");
                ToolTip.SetTip(unity, open ? L.T("Unity에서 이미 열려 있습니다") : L.T("Unity Hub로 설치한 ") + p.UnityVersion + L.T(" 에디터로 엽니다"));
                unity.IsEnabled = !busy && !open;
                unity.Click += async (_, _) => await OpenInUnity();
                actions.Children.Add(unity);
            }
            var last = p.Exists ? Backups.Undoable(paths, p, out _) : null;
            if (last != null)
            {
                var undo = Ui.Button(L.T("되돌리기"), "ghost small");
                ToolTip.SetTip(undo, L.T("마지막 작업 전으로: ") + Pretty(last.Summary));
                undo.IsEnabled = !busy;
                undo.Click += async (_, _) => await Undo(last);
                actions.Children.Add(undo);
            }
            if (p.Exists && HasHistory(p))
            {
                var hist = Ui.Button(L.T("작업 기록"), "ghost small");
                ToolTip.SetTip(hist, L.T("이 앱으로 한 설치와 제거, 그리고 백업 폴더"));
                hist.Click += async (_, _) => await History(p);
                actions.Children.Add(hist);
            }
            var refresh = Ui.Button(L.T("목록 새로 고침"), "ghost small");
            ToolTip.SetTip(refresh, L.T("저장소에서 최신 패키지 목록을 받아 옵니다"));
            refresh.IsEnabled = !busy;
            refresh.Click += async (_, _) => await RefreshListings();
            actions.Children.Add(refresh);
            if (page == Page.Installed && ups.Count > 1)
            {
                var all = Ui.Button(L.T("모두 업데이트 (") + ups.Count + ")", "primary small");
                all.IsEnabled = !busy && p.Exists;
                all.Click += async (_, _) => await Install(ups.ToDictionary(u => u.have.Name, u => u.latest.Version, StringComparer.Ordinal));
                actions.Children.Add(all);
            }
            Grid.SetColumn(actions, 3);
            tabs.Children.Add(actions);
            head.Children.Add(tabs);
            head.Children.Add(new Border { Height = 1, Background = Ui.Line });

            // the list and the search box live across renders; take them off the old page first
            Detach(list); Detach(search); Detach(resultCount);
            var content = new StackPanel { Spacing = 10, Margin = new Thickness(24, 14, 24, 24) };
            if (page == Page.Add)
            {
                content.Children.Add(search);
                content.Children.Add(resultCount);
            }
            content.Children.Add(new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = list });
            FillList();

            var dock = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);
            dock.Children.Add(new ScrollViewer { Content = content });
            return dock;
        }

        Control Tab(string text, int count, Page target, int col)
        {
            bool sel = page == target;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(Ui.Text(text, bold: sel, fg: sel ? Ui.Ink : Ui.Sub));
            if (count >= 0) row.Children.Add(Ui.Text(count.ToString(), "faint"));
            var stack = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
            stack.Children.Add(row);
            stack.Children.Add(new Border { Height = 2, Background = sel ? Ui.Ink : Brushes.Transparent });
            var b = Ui.Plain(stack, text, "tab");
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.VerticalAlignment = VerticalAlignment.Bottom;
            b.CornerRadius = new CornerRadius(0);
            b.Click += (_, _) =>
            {
                if (page == target) return;
                page = target; expanded = null; RenderAll();
                if (target == Page.Add) Dispatcher.UIThread.Post(() => search.Focus());
            };
            Grid.SetColumn(b, col);
            return b;
        }

        void FillList()
        {
            if (expanded == null) lastOpened = null;
            list.Children.Clear();
            var p = current;
            if (p == null) return;
            bool open = p.Exists && p.UnityOpen();
            if (page == Page.Installed)
            {
                if (p.Installed.Count == 0) { list.Children.Add(Empty(L.T("설치된 VPM 패키지가 없습니다"), L.T("'추가하기'에서 패키지를 찾아 설치하세요."))); return; }
                var ups = Updates(p).ToDictionary(u => u.have.Name, u => u.latest, StringComparer.Ordinal);
                // updates first, then by name
                var rows = p.Installed.Values.OrderBy(ip => ups.ContainsKey(ip.Name) ? 0 : 1).ThenBy(PkgTitle, StringComparer.CurrentCultureIgnoreCase).ToList();
                picked.RemoveWhere(n => !p.Installed.ContainsKey(n));
                if (picked.Count > 0)
                {
                    // what is ticked, and the one button that removes it
                    var bar = new DockPanel { Background = Ui.Shade };
                    var go = Ui.Button(L.T("선택한 패키지 지우기"), "ghost small danger");
                    go.IsEnabled = !busy && p.Exists;
                    go.Margin = new Thickness(0, 6, 8, 6);
                    go.Click += async (_, _) => await Remove(picked.ToList());
                    DockPanel.SetDock(go, Dock.Right);
                    bar.Children.Add(go);
                    var none = Ui.Button(L.T("선택 해제"), "link");
                    none.Margin = new Thickness(0, 0, 14, 0);
                    none.Click += (_, _) => { picked.Clear(); FillList(); };
                    DockPanel.SetDock(none, Dock.Right);
                    bar.Children.Add(none);
                    bar.Children.Add(new TextBlock { Text = picked.Count + L.T("개 선택됨"), Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.Bold });
                    list.Children.Add(bar);
                    list.Children.Add(Divider());
                }
                for (int i = 0; i < rows.Count; i++)
                {
                    if (i > 0) list.Children.Add(Divider());
                    ups.TryGetValue(rows[i].Name, out var latest);
                    list.Children.Add(PackageRow(rows[i].Name, PkgTitle(rows[i]), rows[i], latest, open));
                }
            }
            else
            {
                var q = (search.Text ?? "").Trim();
                var rows = cat.Names.Where(n => !p.Installed.ContainsKey(n))
                    .Select(n => Offered(n).FirstOrDefault(v => !v.Version.IsPrerelease && p.UnityAllows(v.Unity)) ?? Offered(n).FirstOrDefault())
                    .Where(v => v != null)
                    .Where(v => q.Length == 0 || v.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || (v.DisplayName ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || (v.Author ?? "").Contains(q, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(v => v.Title.TrimStart('[', '('), StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                resultCount.Text = q.Length > 0 ? "'" + q + L.T("' 검색 결과 ") + rows.Count + L.T("개") : L.T("설치할 수 있는 패키지 ") + rows.Count + L.T("개");
                if (q.Length == 0 && SuggestHaetae(p))
                {
                    list.Children.Add(HaetaeSuggestion(p));
                    list.Children.Add(Divider());
                }
                if (rows.Count == 0) { list.Children.Add(Empty(q.Length > 0 ? L.T("찾는 패키지가 없습니다") : L.T("추가할 수 있는 패키지가 없습니다"), q.Length > 0 ? L.T("다른 이름으로 찾아 보거나, 저장소 목록을 새로 고쳐 보세요.") : "")); return; }
                for (int i = 0; i < rows.Count && i < addShown; i++)
                {
                    if (i > 0) list.Children.Add(Divider());
                    list.Children.Add(PackageRow(rows[i].Name, rows[i].Title, null, rows[i], open));
                }
                if (rows.Count > addShown)
                {
                    var more = Ui.Button((rows.Count - addShown) + L.T("개 더 보기"), "link");
                    more.HorizontalAlignment = HorizontalAlignment.Center;
                    more.Margin = new Thickness(0, 12);
                    more.Click += (_, _) => { addShown += 60; FillList(); };
                    list.Children.Add(Divider());
                    list.Children.Add(more);
                }
            }
        }

        // ---- Haetae for Unity: one line at the top of '추가하기' while a project does not have it

        string HaetaeOffFile => Path.Combine(paths.DataFolder, "suggest-haetae-off");

        bool SuggestHaetae(ProjectState p) =>
            p.Exists && !p.Installed.ContainsKey(Catalog.HaetaePackage) && !p.Installed.ContainsKey("com.haetae.editor") && !File.Exists(HaetaeOffFile);

        Control HaetaeSuggestion(ProjectState p)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Background = Ui.Shade };
            var logo = Ui.Logo(26, Ui.Ink, 6);
            logo.Margin = new Thickness(12, 10, 12, 10);
            g.Children.Add(logo);
            var col = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 12, 8) };
            col.Children.Add(Ui.Text(L.T("Unity에도 Haetae 넣기"), bold: true));
            col.Children.Add(Ui.Text(L.T(".unitypackage를 가져오기 전에 Unity 안에서 같은 방식으로 검사합니다."), "sub", wrap: true));
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            var off = Ui.Button(L.T("다시 보지 않기"), "link");
            off.Click += (_, _) =>
            {
                try { Directory.CreateDirectory(paths.DataFolder); File.WriteAllText(HaetaeOffFile, ""); } catch (Exception) { }
                FillList();
            };
            right.Children.Add(off);
            var add = Ui.Button(L.T("추가"), "primary small");
            add.IsEnabled = !busy;
            add.Click += async (_, _) => await AddHaetae();
            right.Children.Add(add);
            Grid.SetColumn(right, 2);
            g.Children.Add(right);
            return g;
        }

        /// <summary>Installs Haetae through the usual review. Its listing is fetched first if this app has not got it yet (only that one).</summary>
        async Task AddHaetae()
        {
            if (busy || overlay.Asking) return;
            if (Offered(Catalog.HaetaePackage).Count == 0)
            {
                var repo = cat.Repos.FirstOrDefault(r => OwnRepos.Same(r.Url, Haetae.VpmManifest.HaetaeListing));
                if (repo == null) return;
                busy = true;
                bool stopped = false;
                try
                {
                    using var stop = new CancellationTokenSource();
                    overlay.Progress(L.T("Haetae 목록 받는 중"), Haetae.VpmManifest.HaetaeListing, stop.Cancel);
                    await Stoppable(() => { Listings.Refresh(paths, new[] { repo }, null, null, stop.Token); return true; }, stop.Token);
                    overlay.Close(1);
                }
                catch (OperationCanceledException) { stopped = true; }
                finally { if (!overlay.Asking) overlay.Close(0); busy = false; }
                var why = repo.Problems.LastOrDefault();   // a failed fetch is noted on this repository object, before the reload replaces it
                await LoadAll(current?.Path);
                if (stopped) return;
                if (Offered(Catalog.HaetaePackage).Count == 0)
                {
                    await Dialogs.Message(overlay, L.T("Haetae 목록을 받지 못했습니다"), new[] { why ?? L.T("목록에 Haetae가 없습니다.") });
                    return;
                }
            }
            await Install(new Dictionary<string, SemVer>(StringComparer.Ordinal) { [Catalog.HaetaePackage] = null });
        }

        /// <summary>A repository without a name shows as its host, not a long URL.</summary>
        static string RepoName(Repository r)
        {
            var s = r.ToString();
            return s.StartsWith("http", StringComparison.OrdinalIgnoreCase) && Ui.Host(s).Length > 0 ? Ui.Host(s) : s;
        }

        static void Detach(Control c)
        {
            switch (c.Parent)
            {
                case Panel p: p.Children.Remove(c); break;
                case Decorator d: d.Child = null; break;
                case ContentControl cc: cc.Content = null; break;
            }
        }

        static Control Divider() => new Border { Height = 1, Background = Ui.Line };

        string PkgTitle(InstalledPackage ip)
        {
            if (!string.IsNullOrWhiteSpace(ip.DisplayName) && ip.DisplayName != ip.Name) return ip.DisplayName;
            return cat.Versions(ip.Name).FirstOrDefault()?.Title ?? ip.Name;
        }

        static Control Empty(string title, string text)
        {
            var s = new StackPanel { Spacing = 4, Margin = new Thickness(20, 28), HorizontalAlignment = HorizontalAlignment.Center };
            s.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center });
            if (text.Length > 0) s.Children.Add(new TextBlock { Text = text, Foreground = Ui.Sub, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
            return s;
        }

        /// <summary>One package: installed (have != null) or available. Clicking the row opens details with a version picker.</summary>
        Control PackageRow(string name, string title, InstalledPackage have, PackageVersion offer, bool open)
        {
            var p = current;
            bool isOpen = expanded == name;
            var info = offer ?? Offered(name).FirstOrDefault() ?? cat.Versions(name).FirstOrDefault();
            bool can = !busy && p.Exists;

            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(8, 9), Background = Brushes.Transparent };
            var col = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var t = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            t.Children.Add(Ui.Text(title, bold: true));
            if (have != null && have.MissingFolder) t.Children.Add(Ui.Chip(L.T("폴더 없음"), Ui.Warn, Brushes.Black));
            col.Children.Add(t);
            var sub = name;
            if (info?.Repo != null)
            {
                sub += "   ·   " + RepoName(info.Repo);
                var others = cat.Providers(name).Count - 1;
                if (others > 0) sub += L.T(" 외 ") + others + L.T("곳");
            }
            else if (have != null) sub += L.T("   ·   저장소 목록에 없음");
            if (have != null && !have.Direct) sub += L.T("   ·   다른 패키지에 필요해서 설치됨");
            col.Children.Add(Ui.Text(sub, "faint"));
            g.Children.Add(col);

            var ver = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            if (have != null)
            {
                ver.Children.Add(Ui.Text(have.Version?.ToString() ?? "?", fg: offer != null ? Ui.Sub : Brush.Parse("#D0D0D0")));
                if (offer != null)
                {
                    ver.Children.Add(Ui.Text("→", fg: Ui.Faint));
                    ver.Children.Add(Ui.Text(offer.Version.ToString(), fg: Ui.Good, bold: true));
                }
            }
            else if (offer != null) ver.Children.Add(Ui.Text(offer.Version.ToString(), fg: Ui.Sub));
            Grid.SetColumn(ver, 1);
            g.Children.Add(ver);

            var act = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            if (have != null && offer != null)
            {
                var b = Ui.Button(L.T("업데이트"), "primary small");
                b.IsEnabled = can;
                var v = offer.Version;
                b.Click += async (_, _) => await Install(new Dictionary<string, SemVer>(StringComparer.Ordinal) { [name] = v });
                act.Children.Add(b);
            }
            else if (have == null && offer != null)
            {
                var b = Ui.Button(L.T("설치"), "ghost small");
                b.IsEnabled = can;
                b.Click += async (_, _) => await Install(new Dictionary<string, SemVer>(StringComparer.Ordinal) { [name] = null });
                act.Children.Add(b);
            }
            var chev = Ui.Plain(new TextBlock { Text = isOpen ? "⌃" : "⌄", Foreground = Ui.Sub, FontSize = 14 }, isOpen ? title + L.T(" 자세히 닫기") : title + L.T(" 자세히 보기"), "chev");
            ToolTip.SetTip(chev, isOpen ? L.T("닫기") : L.T("자세히"));
            chev.Click += (_, _) => { expanded = isOpen ? null : name; FillList(); };
            act.Children.Add(chev);
            Grid.SetColumn(act, 2);
            g.Children.Add(act);
            // buttons handle their own presses, so this is a click on the row itself
            g.PointerPressed += (_, _) =>
            {
                if (overlay.Asking) return;
                expanded = isOpen ? null : name;
                FillList();
            };

            var stack = new StackPanel();
            if (have != null)
            {
                // installed: a box to tick it for removal (several can go at once)
                var line = new DockPanel();
                var tick = new CheckBox { IsChecked = picked.Contains(name), IsEnabled = can, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), MinWidth = 0 };
                ToolTip.SetTip(tick, L.T("지울 패키지로 고르기"));
                Avalonia.Automation.AutomationProperties.SetName(tick, title + L.T(" 고르기"));
                tick.IsCheckedChanged += (_, _) =>
                {
                    if (tick.IsChecked == true) picked.Add(name); else picked.Remove(name);
                    FillList();
                };
                DockPanel.SetDock(tick, Dock.Left);
                line.Children.Add(tick);
                g.Margin = new Thickness(0, 9, 8, 9);
                line.Children.Add(g);
                stack.Children.Add(line);
            }
            else stack.Children.Add(g);
            if (isOpen)
            {
                var details = Details(name, have, info, can);
                stack.Children.Add(details);
                if (name != lastOpened) Motion.In(details, -4, 150);
                lastOpened = name;
            }
            var row = new Border { Child = stack };
            row.Classes.Add("row");
            if (isOpen) row.Background = Ui.Shade;
            return row;
        }

        string lastOpened;

        Control Details(string name, InstalledPackage have, PackageVersion info, bool can)
        {
            var d = new StackPanel { Spacing = 6, Margin = new Thickness(8, 0, 8, 14) };
            if (!string.IsNullOrWhiteSpace(info?.Description)) d.Children.Add(Ui.Text(info.Description, fg: Brush.Parse("#C4C4C4"), wrap: true));
            var meta = new List<string>();
            if (!string.IsNullOrWhiteSpace(info?.Author)) meta.Add(L.T("제작: ") + info.Author);
            var providers = cat.Providers(name);
            if (info?.Repo != null && providers.Count < 2) meta.Add(L.T("저장소: ") + RepoName(info.Repo) + (Ui.Host(info.Repo.Url).Length > 0 ? " (" + Ui.Host(info.Repo.Url) + ")" : ""));
            if (!string.IsNullOrEmpty(info?.Unity)) meta.Add("Unity " + info.Unity + L.T(" 이상"));
            if (meta.Count > 0) d.Children.Add(Ui.Text(string.Join("   ·   ", meta), "sub", wrap: true));
            var deps = info != null ? info.Deps : have?.Deps;
            if (deps != null && deps.Count > 0)
                d.Children.Add(Ui.Text(L.T("함께 필요한 패키지: ") + string.Join(", ", deps.Select(kv => (cat.Versions(kv.Key).FirstOrDefault()?.Title ?? kv.Key) + " " + kv.Value)), "sub", wrap: true));
            var users = current.Installed.Values.Where(x => x.Name != name && x.Deps.ContainsKey(name)).Select(PkgTitle).ToList();
            if (users.Count > 0) d.Children.Add(Ui.Text(L.T("이 패키지를 쓰는 패키지: ") + string.Join(", ", users), "sub", wrap: true));

            if (providers.Count > 1)
            {
                // several repositories offer this name: the user says which one to take it from
                var from = providers.FirstOrDefault(r => r.Key == Picked(name)) ?? cat.DefaultProvider(name) ?? providers[0];
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
                line.Children.Add(Ui.Text(L.T("저장소"), "sub"));
                var choose = new ComboBox
                {
                    MinWidth = 180, VerticalAlignment = VerticalAlignment.Center,
                    ItemsSource = providers.Select(r => RepoName(r) + (Ui.Host(r.Url).Length > 0 && Ui.Host(r.Url) != RepoName(r) ? "  (" + Ui.Host(r.Url) + ")" : "")).ToList(),
                    SelectedIndex = providers.IndexOf(from),
                };
                choose.IsEnabled = !busy;
                choose.SelectionChanged += (_, _) =>
                {
                    if (choose.SelectedIndex < 0 || providers[choose.SelectedIndex] == from) return;
                    provider[name] = providers[choose.SelectedIndex].Key;
                    FillList();
                };
                line.Children.Add(choose);
                line.Children.Add(Ui.Text(L.T("같은 이름을 저장소 ") + providers.Count + L.T("곳에서 제공합니다. 고른 곳에서만 받습니다."), "faint"));
                d.Children.Add(line);
            }

            var versions = Offered(name).Where(v => current.UnityAllows(v.Unity)).ToList();
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
            if (versions.Count > 0)
            {
                var pick = new ComboBox
                {
                    MinWidth = 180, VerticalAlignment = VerticalAlignment.Center,
                    ItemsSource = versions.Select(v => v.Version + (v.Version.IsPrerelease ? L.T("  (미리보기)") : "") + (have?.Version != null && v.Version.Equals(have.Version) ? L.T("  (지금 버전)") : "")).ToList(),
                };
                int def = versions.FindIndex(v => !v.Version.IsPrerelease);
                pick.SelectedIndex = def < 0 ? 0 : def;
                bar.Children.Add(Ui.Text(L.T("버전"), "sub"));
                bar.Children.Add(pick);
                var go = Ui.Button(have == null ? L.T("이 버전 설치") : L.T("이 버전으로 바꾸기"), "ghost small");
                go.IsEnabled = can;
                go.Click += async (_, _) =>
                {
                    var v = versions[Math.Max(0, pick.SelectedIndex)].Version;
                    if (have?.Version != null && v.Equals(have.Version)) { await Dialogs.Message(overlay, L.T("이미 설치된 버전입니다"), new[] { L.T("다른 버전을 고르세요.") }); return; }
                    var title = have != null ? PkgTitle(have) : info?.Title ?? name;
                    var notes = new List<string>();
                    if (have?.Version != null && v < have.Version)
                        notes.Add(L.T("예전 버전으로 바꿉니다 (") + have.Version + " → " + v + L.T("). 예전 버전에는 나중에 고쳐진 문제가 남아 있을 수 있습니다."));
                    if (v.IsPrerelease)
                        notes.Add(L.T("미리보기 버전입니다. 아직 시험 중인 버전이라 문제가 있을 수 있습니다."));
                    if (notes.Count > 0)
                    {
                        notes.Add(L.T("다른 패키지와 맞지 않으면 설치하기 전에 알립니다."));
                        if (!await Dialogs.Confirm(overlay, title + " " + v + L.T("(으)로 바꿀까요?"), string.Join("\n", notes), L.T("계속"))) return;
                    }
                    await Install(new Dictionary<string, SemVer>(StringComparer.Ordinal) { [name] = v });
                };
                bar.Children.Add(go);
                var look = Ui.Button(L.T("검사만 하기"), "ghost small");
                ToolTip.SetTip(look, L.T("고른 버전을 받아서 메모리에서 검사만 합니다. 설치하지 않습니다."));
                look.IsEnabled = !busy;
                look.Click += async (_, _) => await CheckOnly(versions[Math.Max(0, pick.SelectedIndex)]);
                bar.Children.Add(look);
            }
            d.Children.Add(bar);
            return d;
        }

        Control ReposPage()
        {
            var head = new StackPanel { Spacing = 4, Margin = new Thickness(24, 20, 24, 0) };
            var tr = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            tr.Children.Add(Ui.Text(L.T("저장소"), size: 20, bold: true));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var refresh = Ui.Button(L.T("목록 새로 고침"), "ghost small");
            refresh.IsEnabled = !busy;
            refresh.Click += async (_, _) => await RefreshListings();
            buttons.Children.Add(refresh);
            var addRepo = Ui.Button(L.T("+ 저장소 추가"), "primary small");
            addRepo.IsEnabled = !busy;
            addRepo.Click += async (_, _) => await AddRepo();
            buttons.Children.Add(addRepo);
            Grid.SetColumn(buttons, 1);
            tr.Children.Add(buttons);
            head.Children.Add(tr);
            head.Children.Add(Ui.Text(L.T("VCC에 추가한 저장소는 읽기만 합니다. 여기서 추가한 저장소는 이 앱에만 추가되고, 여기서 뺄 수 있습니다."), "sub", wrap: true));

            // packages (not versions) each repository offers
            var perRepo = cat.Names.SelectMany(n => cat.Versions(n).Select(v => v.Repo).Distinct()).Where(r => r != null).GroupBy(r => r).ToDictionary(g => g.Key, g => g.Count());
            var rows = new StackPanel();
            for (int i = 0; i < cat.Repos.Count; i++)
            {
                var r = cat.Repos[i];
                if (i > 0) rows.Children.Add(Divider());
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 9) };
                var col = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                var t = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                t.Children.Add(Ui.Text(RepoName(r), bold: true));
                if (r.VrchatOfficial) t.Children.Add(Ui.Text(L.T("VRChat 공식"), fg: Ui.Good, size: 12));
                else if (r.Official) t.Children.Add(Ui.Text(L.T("VRChat 큐레이션"), "sub"));
                else if (r.Builtin) t.Children.Add(Ui.Text(L.T("Haetae 공식 · 기본 포함"), "sub"));
                else if (!r.Local) t.Children.Add(Ui.Text(r.Own ? L.T("이 앱에서 추가") : "VCC", "faint"));
                col.Children.Add(t);
                var host = Ui.Host(r.Url);
                if (r.Local)
                {
                    var manage = Ui.Button(L.T("설정에서 관리"), "link small");
                    manage.HorizontalAlignment = HorizontalAlignment.Left;
                    manage.Click += (_, _) => { page = Page.Settings; RenderAll(); };
                    col.Children.Add(manage);
                }
                else col.Children.Add(Ui.Text((host.Length > 0 ? host + "   ·   " : "") + L.T("목록 받은 때: ") + Ui.Ago(r.ListingTime), "faint"));
                foreach (var pr in r.Problems.Take(3)) col.Children.Add(Ui.Text(pr, fg: Ui.Warn, size: 12, wrap: true));
                g.Children.Add(col);
                var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
                right.Children.Add(Ui.Text(L.T("패키지 ") + (perRepo.TryGetValue(r, out var pc) ? pc : 0), "sub"));
                if (r.Own)
                {
                    var take = Ui.Button(L.T("빼기"), "link");
                    var repo = r;
                    take.Click += async (_, _) => await RemoveRepo(repo);
                    right.Children.Add(take);
                }
                Grid.SetColumn(right, 1);
                g.Children.Add(right);
                rows.Children.Add(g);
            }
            var content = new StackPanel { Margin = new Thickness(24, 14, 24, 24) };
            content.Children.Add(new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 1), Child = rows });

            var dock = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);
            dock.Children.Add(new ScrollViewer { Content = content });
            return dock;
        }

        Control SettingsPage()
        {
            var head = new StackPanel { Spacing = 4, Margin = new Thickness(24, 20, 24, 0) };
            head.Children.Add(Ui.Text(L.T("설정"), size: 20, bold: true));
            head.Children.Add(Ui.Text(L.T("이 앱에서만 쓰는 설정입니다. VCC의 설정은 바꾸지 않습니다."), "sub", wrap: true));
            var content = new StackPanel { Margin = new Thickness(24, 10, 24, 24), Spacing = 6 };

            Control Section(string title, string note, Button action)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 18, 0, 2) };
                var t = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 20, 0) };
                t.Children.Add(Ui.Text(title, bold: true, size: 15));
                if (note != null) t.Children.Add(Ui.Text(note, "faint", wrap: true));
                g.Children.Add(t);
                if (action != null) { action.VerticalAlignment = VerticalAlignment.Bottom; Grid.SetColumn(action, 1); g.Children.Add(action); }
                return g;
            }
            Control Rows(List<Control> items)
            {
                var rows = new StackPanel();
                for (int i = 0; i < items.Count; i++) { if (i > 0) rows.Children.Add(Divider()); rows.Children.Add(items[i]); }
                return new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 1), Child = rows };
            }
            Control Row(string title, string sub, string tag, Button act, string warn = null)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 9) };
                var col = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 12, 0) };
                var t = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                t.Children.Add(Ui.Text(title, bold: true));
                if (tag != null) t.Children.Add(Ui.Text(tag, "faint"));
                col.Children.Add(t);
                if (sub != null) { var s = Ui.Text(sub, "faint"); s.TextTrimming = TextTrimming.PrefixCharacterEllipsis; col.Children.Add(s); }
                if (warn != null) col.Children.Add(Ui.Text(warn, fg: Ui.Warn, size: 12, wrap: true));
                g.Children.Add(col);
                if (act != null) { act.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(act, 1); g.Children.Add(act); }
                return g;
            }

            // Unity editors
            var addEditor = Ui.Button(L.T("+ 에디터 추가"), "ghost small");
            addEditor.IsEnabled = !busy;
            addEditor.Click += async (_, _) => await AddEditor();
            content.Children.Add(Section(L.T("Unity 에디터"), L.T("Unity Hub로 설치한 에디터는 자동으로 찾습니다. 어느 에디터든 열기 전에 Unity Technologies의 서명을 확인합니다."), addEditor));
            var eds = UnityEditors.All(paths).OrderByDescending(e => e.Version, Comparer<string>.Create(CompareUnity)).ToList();
            var edRows = new List<Control>();
            foreach (var e in eds)
            {
                Button take = null;
                if (e.Added)
                {
                    take = Ui.Button(L.T("빼기"), "link");
                    var exe = e.Exe;
                    take.Click += async (_, _) => { UnityEditors.Remove(paths, exe); Toast(L.T("에디터를 뺐습니다: ") + exe); RenderAll(); await Task.CompletedTask; };
                }
                edRows.Add(Row("Unity " + e.Version, e.Exe, e.Added ? L.T("직접 추가") : "Unity Hub", take));
            }
            if (edRows.Count == 0) edRows.Add(Row(L.T("찾은 에디터가 없습니다"), null, null, null));
            content.Children.Add(Rows(edRows));

            // folders
            content.Children.Add(Section(L.T("폴더"), null, null));
            Button Change(string title, Action<string> set)
            {
                var b = Ui.Button(L.T("바꾸기"), "link");
                b.IsEnabled = !busy;
                b.Click += async (_, _) =>
                {
                    var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
                    var f = picked.FirstOrDefault()?.TryGetLocalPath();
                    if (string.IsNullOrEmpty(f)) return;
                    set(f);
                    RenderAll();
                };
                return b;
            }
            content.Children.Add(Rows(new List<Control>
            {
                Row(L.T("새 프로젝트를 만드는 곳"), Folders.NewProjects(paths), null, Change(L.T("새 프로젝트를 둘 폴더 고르기"), f => Folders.SetNewProjects(paths, f))),
                Row(L.T("백업을 저장하는 곳"), Folders.Backups(paths), null, Change(L.T("백업을 둘 폴더 고르기"), f => Folders.SetBackups(paths, f))),
            }));

            // package folders on this computer
            var addLocal = Ui.Button(L.T("+ 패키지 폴더 추가"), "ghost small");
            addLocal.IsEnabled = !busy;
            addLocal.Click += async (_, _) => await AddLocalPackage();
            content.Children.Add(Section(L.T("내 컴퓨터의 패키지"), L.T("package.json이 있는 패키지 폴더를 추가하면 '추가하기'에 나옵니다. 설치할 때 다른 패키지처럼 메모리에서 묶어서 검사합니다. 폴더 안의 링크와 .git 폴더는 넣지 않습니다."), addLocal));
            var locRows = new List<Control>();
            foreach (var e in LocalPackages.List(paths))
            {
                string problem;
                var pv = LocalPackages.Read(e.Folder, null, out problem);
                Button take = null;
                if (!e.FromVcc)
                {
                    take = Ui.Button(L.T("빼기"), "link");
                    var folder = e.Folder;
                    take.Click += async (_, _) => { LocalPackages.Remove(paths, folder); Toast(L.T("패키지 폴더를 뺐습니다: ") + folder); await LoadAll(current?.Path); };
                }
                locRows.Add(Row(pv != null ? pv.Title + "  " + pv.Version : Path.GetFileName(e.Folder), e.Folder, e.FromVcc ? "VCC" : L.T("이 앱에서 추가"), take, problem));
            }
            if (locRows.Count == 0) locRows.Add(Row(L.T("추가한 패키지 폴더가 없습니다"), null, null, null));
            content.Children.Add(Rows(locRows));

            // this app's own updates
            var mine = AppUpdate.Current(typeof(MainWindow).Assembly);
            content.Children.Add(Section(L.T("이 앱의 새 버전"), null, null));
            bool checking = AppUpdate.Enabled(paths);
            var flip = Ui.Button(checking ? L.T("끄기") : L.T("켜기"), "link");
            flip.Click += (_, _) =>
            {
                AppUpdate.SetEnabled(paths, !checking);
                if (checking) updateLink.IsVisible = false; else _ = CheckAppUpdate();
                RenderAll();
            };
            var open = Ui.Button(L.T("릴리스 페이지"), "link");
            open.Click += (_, _) => OpenReleasePage();
            content.Children.Add(Rows(new List<Control>
            {
                Row(L.T("새 버전 확인"), L.T("하루에 한 번 GitHub에서 최신 버전 번호만 확인합니다. 받거나 설치하지는 않습니다."), checking ? L.T("켜짐") : L.T("꺼짐"), flip),
                Row(L.T("지금 버전"), mine != null ? "v" + mine : "?", null, open),
            }));

            var dock = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);
            dock.Children.Add(new ScrollViewer { Content = content });
            return dock;
        }

        async Task AddEditor()
        {
            if (busy || overlay.Asking) return;
            var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L.T("Unity.exe 고르기"), AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Unity.exe") { Patterns = new[] { "Unity.exe" } } },
            });
            var exe = picked.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrEmpty(exe)) return;
            string version = null;
            var problem = await Task.Run(() => UnityEditors.AddProblem(paths, exe, out version));
            if (problem != null) { await Dialogs.Message(overlay, L.T("에디터를 추가할 수 없습니다"), new[] { problem }); return; }
            UnityEditors.Add(paths, exe);
            Toast(L.T("에디터를 추가했습니다: Unity ") + version);
            RenderAll();
        }

        async Task AddLocalPackage()
        {
            if (busy || overlay.Asking) return;
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("패키지 폴더 고르기 (package.json이 있는 폴더)"), AllowMultiple = false });
            var folder = picked.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrEmpty(folder)) return;
            var problem = LocalPackages.AddProblem(paths, folder);
            if (problem != null) { await Dialogs.Message(overlay, L.T("추가할 수 없습니다"), new[] { problem }); return; }
            LocalPackages.Add(paths, folder);
            Toast(L.T("패키지 폴더를 추가했습니다: ") + folder);
            await LoadAll(current?.Path);
        }

        // ---------------------------------------------------------------- actions

        /// <summary>한국어 · 日本語 at the foot of the sidebar; each name is written in its own language.</summary>
        Control LanguageRow()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(12, 0, 12, 8) };
            foreach (var (lang, name) in new[] { (Lang.Korean, "한국어"), (Lang.Japanese, "日本語") })
            {
                if (lang == Loc.Current) { var t = Ui.Text(name, size: 12); t.Margin = new Thickness(4, 4); row.Children.Add(t); continue; }
                var b = Ui.Button(name, "link small");
                b.Click += (_, _) => Switch(lang);
                row.Children.Add(b);
            }
            return row;
        }

        /// <summary>Saves the language and opens the window again in it (nothing is going on: no install, no dialog).</summary>
        void Switch(Lang lang)
        {
            if (busy || overlay.Asking) return;
            Language.Save(paths, lang);
            var w = new MainWindow { Width = Width, Height = Height, Position = Position, WindowState = WindowState };
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = w;
            w.Show();
            Close();
        }

        /// <summary>The right of the status line: repositories, packages, and the age of the oldest list.</summary>
        void Info()
        {
            int names = cat.Names.Count();
            var times = cat.Repos.Where(r => r.ListingTime != null).Select(r => r.ListingTime.Value).ToList();
            var text = L.T("저장소 ") + cat.Repos.Count + L.T("개   ·   패키지 ") + names.ToString("N0") + L.T("개");
            if (times.Count == 0) { info.Text = text; info.Foreground = Ui.Faint; ToolTip.SetTip(info, null); return; }
            var oldest = times.Min();
            bool stale = DateTime.UtcNow - oldest > TimeSpan.FromDays(7);
            info.Text = text + L.T("   ·   목록 받은 때: ") + Ui.Ago(oldest) + (stale ? L.T("  (오래됨, 새로 고치면 새 버전이 보일 수 있습니다)") : "");
            info.Foreground = stale ? Ui.Warn : Ui.Faint;
            ToolTip.SetTip(info, string.Join("\n", cat.Repos.Where(r => !r.Local).Select(r => RepoName(r) + ": " + Ui.Ago(r.ListingTime))));
        }

        /// <summary>What just happened, in the status line at the bottom (stays until the next action).</summary>
        void Toast(string text)
        {
            status.Text = DateTime.Now.ToString("HH:mm") + "   " + text;
            Motion.In(status, 4, 220);
        }

        /// <summary>Once a day at most: is a newer release of this app out? Only shown as a link at the foot of the sidebar.</summary>
        async Task CheckAppUpdate()
        {
            var p = paths;
            var mine = AppUpdate.Current(typeof(MainWindow).Assembly);
            SemVer newer = null;
            try { newer = await Task.Run(() => AppUpdate.Check(p, mine)); } catch (Exception) { }
            updateLink.IsVisible = newer != null;
            if (newer == null) return;
            updateLink.Content = Ui.Text(L.T("새 버전 ") + newer + L.T("이 나왔습니다"), fg: Ui.Good, size: 12);
            ToolTip.SetTip(updateLink, L.T("릴리스 페이지를 브라우저에서 엽니다. 이 앱이 직접 받거나 설치하지는 않습니다."));
        }

        static void OpenReleasePage()
        {
            // a fixed https address only, never one read from the answer
            try { Process.Start(new ProcessStartInfo { FileName = AppUpdate.Page, UseShellExecute = true }); }
            catch (Exception) { }
        }

        static void OpenFolder(string path)
        {
            // only a folder that exists, handed to Explorer as one argument (never through a shell)
            if (!Directory.Exists(path)) return;
            try { Process.Start(new ProcessStartInfo { FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), ArgumentList = { path }, UseShellExecute = false }); }
            catch (Exception) { }
        }

        async Task Install(Dictionary<string, SemVer> targets, string summary = null)
        {
            var p = current;
            if (p == null || busy) return;
            // what the user picked in the details: taken from there only
            var from = targets.Keys.Where(n => Picked(n) != null).ToDictionary(n => n, n => Picked(n), StringComparer.Ordinal);
            var plan = Planner.ForInstall(cat, p, targets, false, from);
            if (!plan.Ok)
            {
                await Dialogs.Message(overlay, L.T("설치할 수 없습니다"), plan.Errors.Count > 0 ? plan.Errors : new List<string> { L.T("설치할 것이 없습니다.") });
                return;
            }
            busy = true;
            try
            {
                using var stop = new CancellationTokenSource();
                overlay.Progress(L.T("받아서 검사하는 중"), L.T("받은 파일은 디스크에 쓰지 않고 메모리에서만 검사합니다."), stop.Cancel);
                var o = Watched(new InstallOptions { Paths = paths, Cancel = stop.Token, ProjectPath = p.Path });
                List<Checked> files;
                try { files = await Stoppable(() => Installer.Prepare(plan, o), stop.Token); }
                catch (OperationCanceledException) { Toast(L.T("받기를 멈췄습니다. 프로젝트는 바뀌지 않았습니다.")); return; }
                int answer;
                var legacy = new List<string>();
                while ((answer = await Dialogs.Review(overlay, plan, files, legacy)) >= 100)
                {
                    // leave one out: plan again without it, and reuse what was already fetched and checked
                    targets = new Dictionary<string, SemVer>(targets, StringComparer.Ordinal);
                    targets.Remove(files[answer - 100].Step.Package.Name);
                    if (targets.Count == 0) return;
                    var again = Planner.ForInstall(cat, p, targets, false, from);
                    if (!again.Ok) { await Dialogs.Message(overlay, L.T("설치할 수 없습니다"), again.Errors.Count > 0 ? again.Errors : new List<string> { L.T("설치할 것이 없습니다.") }); return; }
                    var seen = new Dictionary<string, Checked>(StringComparer.Ordinal);
                    foreach (var f in files) seen[f.Step.Package.Name + "@" + f.Step.Package.Version] = f;
                    var missing = new Plan { Target = again.Target };
                    missing.Steps.AddRange(again.Steps.Where(s => !seen.ContainsKey(s.Package.Name + "@" + s.Package.Version)));
                    if (missing.Steps.Count > 0)
                    {
                        overlay.Progress(L.T("받아서 검사하는 중"), L.T("받은 파일은 디스크에 쓰지 않고 메모리에서만 검사합니다."), stop.Cancel);
                        try { foreach (var f in await Stoppable(() => Installer.Prepare(missing, o), stop.Token)) seen[f.Step.Package.Name + "@" + f.Step.Package.Version] = f; }
                        catch (OperationCanceledException) { Toast(L.T("받기를 멈췄습니다. 프로젝트는 바뀌지 않았습니다.")); return; }
                    }
                    plan = again;
                    files = again.Steps.Select(s =>
                    {
                        var c = seen[s.Package.Name + "@" + s.Package.Version];
                        return new Checked { Step = s, Zip = c.Zip, Sha = c.Sha, Report = c.Report, Error = c.Error, ComparedWith = c.ComparedWith, NewSince = c.NewSince };
                    }).ToList();
                }
                if (answer == 0) return;
                o.AcceptHigh = answer == 2;
                o.AcceptMoved = answer == 2;
                if (summary != null) o.Summary = summary + string.Join(", ", files.Select(f => f.Step.Package.Title + " " + f.Step.Package.Version));
                o.Legacy = legacy.ToList();
                overlay.Progress(L.T("설치하는 중"), L.T("실패하면 프로젝트를 설치 전 상태로 되돌립니다."));
                var fresh = ProjectState.Load(p.Path);
                await Task.Run(() => Installer.Apply(fresh, plan, files, o));
                overlay.Close(1);
                Toast(plan.Steps.Count == 1 ? plan.Steps[0].Package.Title + " " + plan.Steps[0].Package.Version + L.T("을(를) 설치했습니다.") : L.T("패키지 ") + plan.Steps.Count + L.T("개를 설치했습니다."));
            }
            catch (Exception e)
            {
                await Dialogs.Message(overlay, L.T("설치하지 못했습니다"), new[] { e.Message, L.T("프로젝트는 설치 전 상태로 되돌렸습니다.") });
            }
            finally
            {
                if (!overlay.Asking) overlay.Close(0);
                busy = false;
                await LoadAll(p.Path);
            }
        }

        async Task Remove(List<string> names)
        {
            var p = current;
            if (p == null || busy || names.Count == 0) return;
            var plan = Planner.ForRemove(p, names);
            if (!plan.Ok) { await Dialogs.Message(overlay, L.T("지울 수 없습니다"), plan.Errors); return; }
            var titles = names.Select(n => p.Installed.TryGetValue(n, out var ip) ? PkgTitle(ip) : n).ToList();
            var what = names.Count == 1 ? titles[0] : L.T("패키지 ") + names.Count + L.T("개");
            var note = L.T("지운 패키지 폴더와 바뀌기 전 vpm-manifest.json은 백업 폴더에 보관합니다.");
            if (names.Count > 1) note = string.Join(", ", titles) + "\n\n" + note + L.T(" '되돌리기' 한 번으로 모두 돌아옵니다.");
            if (!await Dialogs.Confirm(overlay, what + L.T("을(를) 지울까요?"), note, L.T("지우기"), danger: true)) return;
            busy = true;
            try
            {
                var summary = L.T("제거: ") + string.Join(", ", names.Select((n, i) => titles[i] + (p.Installed.TryGetValue(n, out var g) && g.Version != null ? " " + g.Version : "")));
                await Task.Run(() => Installer.Remove(ProjectState.Load(p.Path), plan, new InstallOptions { Paths = paths, Summary = summary }));
                expanded = null;
                picked.Clear();
                Toast(what + L.T("을(를) 지웠습니다."));
            }
            catch (Exception e)
            {
                await Dialogs.Message(overlay, L.T("지우지 못했습니다"), new[] { e.Message, L.T("프로젝트는 원래 상태로 되돌렸습니다.") });
            }
            finally
            {
                busy = false;
                await LoadAll(p.Path);
            }
        }

        /// <summary>Fetches one version into memory and shows the full report. Nothing is written to the project.</summary>
        async Task CheckOnly(PackageVersion pv)
        {
            if (busy) return;
            busy = true;
            try
            {
                using var stop = new CancellationTokenSource();
                overlay.Progress(L.T("받아서 검사하는 중"), L.T("설치하지 않고 검사만 합니다. 받은 파일은 메모리에서만 검사합니다."), stop.Cancel);
                var plan = new Plan { Target = pv.Name };
                plan.Steps.Add(new PlanStep { Package = pv, Direct = true, Why = "" });
                var o = Watched(new InstallOptions { Paths = paths, Cancel = stop.Token });
                var files = await Stoppable(() => Installer.Prepare(plan, o), stop.Token);
                await ReportView.Show(overlay, files[0]);
            }
            catch (OperationCanceledException) { Toast(L.T("검사를 멈췄습니다.")); }
            finally
            {
                if (!overlay.Asking) overlay.Close(0);
                busy = false;
            }
        }

        /// <summary>
        /// Runs work that only reads (fetching, checking) and returns as soon as the user stops it. The work itself winds
        /// down on its own at its next progress report; whatever it still produces is dropped, and it writes nothing after a stop.
        /// </summary>
        static async Task<T> Stoppable<T>(Func<T> work, CancellationToken stop)
        {
            var task = Task.Run(work);
            var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (stop.Register(() => stopped.TrySetResult(true)))
            {
                if (await Task.WhenAny(task, stopped.Task) != task)
                {
                    _ = task.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
                    throw new OperationCanceledException(stop);
                }
            }
            return await task;
        }

        static readonly System.Text.RegularExpressions.Regex PackageId = new System.Text.RegularExpressions.Regex(@"(?<![\w.\-])[a-z0-9][a-z0-9_\-]*(?:\.[a-z0-9_\-]+)+(?![\w.\-])");

        /// <summary>A change's summary with package names (com.vrchat.worlds) shown as their display names, as older backups wrote the names.</summary>
        string Pretty(string summary)
        {
            if (string.IsNullOrEmpty(summary)) return summary;
            return PackageId.Replace(summary, m => cat.Versions(m.Value).FirstOrDefault()?.Title ?? m.Value);
        }

        /// <summary>What this app is and is not, shown once on first start and again from the name at the top left.</summary>
        async Task Intro()
        {
            if (busy || overlay.Asking) return;
            var panel = new StackPanel { Spacing = 10 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            head.Children.Add(Ui.Logo(28, Ui.Ink, 6));
            head.Children.Add(Ui.Text(L.T("Haetae 패키지 매니저"), "head"));
            var ver = typeof(MainWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion?.Split('+')[0];
            if (!string.IsNullOrEmpty(ver)) { var v = Ui.Text("v" + ver, "faint"); v.VerticalAlignment = VerticalAlignment.Bottom; head.Children.Add(v); }
            panel.Children.Add(head);
            panel.Children.Add(Ui.Text(L.T("실험 기능입니다. VCC처럼 VPM 패키지를 설치하고 업데이트하지만, 설치하기 전에 Haetae로 먼저 검사합니다."), fg: Ui.Ink, wrap: true));
            foreach (var line in new[]
            {
                L.T("받은 패키지는 디스크에 쓰지 않고 메모리에서 검사합니다. 패키지의 코드는 실행하지 않습니다."),
                L.T("검사는 파일과 코드를 읽어 보는 정적 검사입니다. 위험 표시가 곧 악성이라는 뜻은 아니고, 표시가 없다고 안전이 보장되지도 않습니다. 위험 표시가 있으면 '자세히 보기'에서 근거를 확인하세요."),
                L.T("VCC의 설정과 저장소는 읽기만 합니다. 이 앱에서 추가한 저장소는 이 앱에만 추가됩니다."),
                L.T("바꾸기 전의 파일은 백업에 남고, 마지막 작업은 되돌릴 수 있습니다. Unity가 쓰고 있는 파일이 있으면 아무것도 바꾸지 않습니다."),
            })
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("16,*") };
                g.Children.Add(Ui.Text("·", "sub"));
                var t = Ui.Text(line, "sub", wrap: true);
                Grid.SetColumn(t, 1);
                g.Children.Add(t);
                panel.Children.Add(g);
            }
            panel.Children.Add(Ui.Text(L.T("이 안내는 왼쪽 위의 이름을 누르면 다시 볼 수 있습니다."), "faint", wrap: true));
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var go = Ui.Button(L.T("시작하기"), "primary");
            go.IsDefault = true;
            go.Click += (_, _) => overlay.Close(1);
            row.Children.Add(go);
            await overlay.Show(panel, 560, row);
        }

        /// <summary>Whether this project has any backup folder (cheap: no file is read).</summary>
        bool HasHistory(ProjectState p)
        {
            try
            {
                var dir = Backups.FolderFor(paths, p);
                return Directory.Exists(dir) && Directory.EnumerateDirectories(dir).Any();
            }
            catch (Exception) { return false; }
        }

        /// <summary>What this app changed in the project, newest first, and where the backups are. Undo stays the last change only.</summary>
        async Task History(ProjectState p)
        {
            if (busy || overlay.Asking) return;
            var list = await Task.Run(() => Backups.List(paths, p));
            var last = Backups.Undoable(paths, p, out _);
            var panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(Ui.Text(L.T("작업 기록"), "head"));
            panel.Children.Add(Ui.Text(L.T("이 프로젝트에서 이 앱으로 한 설치와 제거입니다. 바뀌기 전의 파일은 백업 폴더에 있습니다. 되돌리기는 마지막 작업만 됩니다."), "sub", wrap: true));
            var rows = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            const int max = 50;
            foreach (var b in list.Take(max))
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("120,*,Auto"), Margin = new Thickness(0, 6) };
                var when = b.Time == default ? "" : b.Time.Date == DateTime.Today ? b.Time.ToString("HH:mm") : b.Time.ToString(L.T("M월 d일 HH:mm"));
                g.Children.Add(Ui.Text(when, "faint"));
                var what = Ui.Text(Pretty(b.Summary) ?? "", fg: Ui.Ink, wrap: true);
                Grid.SetColumn(what, 1);
                g.Children.Add(what);
                if (last != null && string.Equals(last.Dir, b.Dir, StringComparison.OrdinalIgnoreCase))
                {
                    var can = Ui.Text(L.T("되돌릴 수 있음"), "faint", Ui.Good);
                    can.Margin = new Thickness(10, 0, 0, 0);
                    Grid.SetColumn(can, 2);
                    g.Children.Add(can);
                }
                rows.Children.Add(new Border { Height = 1, Background = Ui.Line });
                rows.Children.Add(g);
            }
            if (list.Count == 0) rows.Children.Add(Ui.Text(L.T("기록이 없습니다. 백업 폴더에는 이전 버전의 앱이 만든 백업이 있을 수 있습니다."), "faint", wrap: true));
            if (list.Count > max) rows.Children.Add(Ui.Text(L.T("외 ") + (list.Count - max) + L.T("개는 백업 폴더에 있습니다."), "faint"));
            panel.Children.Add(rows);

            var foot = new DockPanel();
            var close = Ui.Button(L.T("닫기"), "primary");
            close.IsDefault = true;
            close.Click += (_, _) => overlay.Close(0);
            DockPanel.SetDock(close, Dock.Right);
            foot.Children.Add(close);
            var open = Ui.Button(L.T("백업 폴더 열기"), "ghost");
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.Click += (_, _) => OpenFolder(Backups.FolderFor(paths, p));
            foot.Children.Add(open);
            await overlay.Show(panel, 640, foot);
        }

        async Task Undo(Backup last)
        {
            var p = current;
            if (p == null || busy) return;
            var when = last.Time == default ? "" : (last.Time.Date == DateTime.Today ? last.Time.ToString("HH:mm") : last.Time.ToString(L.T("M월 d일 HH:mm"))) + "   ";
            if (!await Dialogs.Confirm(overlay, L.T("마지막 작업을 되돌릴까요?"),
                when + Pretty(last.Summary) + L.T("\n\n이 작업 전의 패키지와 vpm-manifest.json으로 돌아갑니다. 지금 상태도 백업에 남기므로, 되돌린 것을 다시 되돌릴 수 있습니다."), L.T("되돌리기"))) return;
            busy = true;
            try
            {
                await Task.Run(() => Backups.Undo(ProjectState.Load(p.Path), last, new InstallOptions { Paths = paths }));
                expanded = null;
                Toast(L.T("되돌렸습니다: ") + Pretty(last.Summary));
            }
            catch (Exception e)
            {
                await Dialogs.Message(overlay, L.T("되돌리지 못했습니다"), new[] { e.Message, L.T("프로젝트는 원래 상태로 두었습니다.") });
            }
            finally
            {
                busy = false;
                await LoadAll(p.Path);
            }
        }

        /// <summary>Progress for fetching: which package of how many, and how fast the current one comes.</summary>
        InstallOptions Watched(InstallOptions o)
        {
            var started = DateTime.UtcNow;
            int at = 1, of = 1;
            o.Step = (i, n, pv) => { started = DateTime.UtcNow; at = i; of = n; Dispatcher.UIThread.Post(() => overlay.ProgressStep(i, n, pv.Title + " " + pv.Version)); };
            o.Progress = s =>
            {
                // Haetae says "받는 중: 36 MB", or "36 / 120 MB" when the server gave the size
                var m = System.Text.RegularExpressions.Regex.Match(s ?? "", @"(\d+)(?: / (\d+))? MB$");
                var sec = (DateTime.UtcNow - started).TotalSeconds;
                double got = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                if (m.Success && m.Groups[2].Success)
                {
                    double all = int.Parse(m.Groups[2].Value);
                    int i = at, n = of;
                    if (all > 0) Dispatcher.UIThread.Post(() => overlay.ProgressPart(i, n, got / all));
                    if (all > 0) s += "  (" + (int)Math.Round(100 * Math.Min(1, got / all)) + "%)";
                }
                if (m.Success && sec > 0.5) s += "   ·   " + (got / sec).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB/s";
                Dispatcher.UIThread.Post(() => overlay.ProgressLine(s));
            };
            return o;
        }

        /// <summary>
        /// A repository added here: its list is fetched first (https only, through Haetae's fetcher) and shown, with the
        /// names it shares with repositories already in use; only then is it added, to this app's list alone.
        /// </summary>
        async Task AddRepo()
        {
            if (busy) return;
            var box = new TextBox { Watermark = "https://example.com/index.json", MinWidth = 460 };
            var ask = new StackPanel { Spacing = 8 };
            ask.Children.Add(Ui.Text(L.T("저장소 추가"), "head"));
            ask.Children.Add(Ui.Text(L.T("저장소 목록(JSON)의 주소를 넣으세요. 먼저 목록만 받아 어떤 패키지가 들어 있는지 확인하고, 그다음에 추가합니다."), "sub", wrap: true));
            ask.Children.Add(box);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            var no = Ui.Button(L.T("취소"), "ghost");
            var go = Ui.Button(L.T("목록 받아 보기"), "primary");
            go.IsDefault = true;
            no.Click += (_, _) => overlay.Close(0);
            go.Click += (_, _) => overlay.Close(1);
            row.Children.Add(no);
            row.Children.Add(go);
            var shown = overlay.Show(ask, 560, row);
            Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Input);
            if (await shown != 1) return;

            Uri u;
            var problem = OwnRepos.AddressProblem(box.Text, out u);
            if (problem == null && cat.Repos.Any(r => OwnRepos.Same(r.Url, u.AbsoluteUri))) problem = L.T("이미 있는 저장소입니다.");
            if (problem != null) { await Dialogs.Message(overlay, L.T("추가할 수 없습니다"), new[] { problem }); return; }
            var url = u.AbsoluteUri;

            busy = true;
            byte[] bytes;
            OwnRepos.Look look;
            try
            {
                using var stop = new CancellationTokenSource();
                overlay.Progress(L.T("저장소 목록 받는 중"), L.T("목록만 받아서 메모리에서 읽습니다. 아직 아무것도 추가하지 않았습니다."), stop.Cancel);
                overlay.ProgressLine(Ui.Host(url));
                try
                {
                    bytes = await Stoppable(() => Haetae.VpmFetch.Download(url, new Haetae.FetchOptions { MaxBytes = Catalog.MaxListing, TimeoutSeconds = 60 },
                        s => { stop.Token.ThrowIfCancellationRequested(); Dispatcher.UIThread.Post(() => overlay.ProgressLine(s)); }), stop.Token);
                }
                catch (OperationCanceledException) { overlay.Close(0); Toast(L.T("목록 받기를 멈췄습니다.")); return; }
                look = OwnRepos.Preview(bytes, url, cat);
                overlay.Close(0);
            }
            catch (Exception e)
            {
                await Dialogs.Message(overlay, L.T("목록을 받지 못했습니다"), new[] { e.Message });
                return;
            }
            finally { busy = false; }

            if (look.Repo.Count == 0)
            {
                await Dialogs.Message(overlay, L.T("추가할 수 없습니다"), new[] { L.T("저장소 목록 형식이 아니거나, 받을 수 있는 패키지가 없습니다.") }.Concat(look.Repo.Problems).ToList());
                return;
            }

            var panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(Ui.Text(L.T("이 저장소를 추가할까요?"), "head"));
            var name = look.Repo.Name ?? Ui.Host(url);
            panel.Children.Add(Ui.Text(name, size: 15, bold: true, fg: Ui.Ink, wrap: true));
            panel.Children.Add(Ui.Text(Ui.Host(url) + "   ·   " + L.T("패키지 ") + look.Newest.Count + L.T("개"), "sub"));
            foreach (var pr in look.Repo.Problems.Take(4)) panel.Children.Add(Ui.Text(pr, fg: Ui.Warn, wrap: true));
            if (look.Shared.Count > 0)
            {
                panel.Children.Add(Ui.Text(L.T("이미 쓰는 저장소에 있는 이름: ") + string.Join(", ", look.Shared.Take(6)) + (look.Shared.Count > 6 ? L.T(" 외 ") + (look.Shared.Count - 6) + L.T("개") : ""), fg: Ui.Warn, wrap: true));
                panel.Children.Add(Ui.Text(L.T("같은 이름의 다른 패키지일 수 있습니다. 이미 설치한 패키지는 처음 받은 저장소에서 계속 받습니다."), "faint", wrap: true));
            }
            var list = new StackPanel { Spacing = 2, Margin = new Thickness(0, 6, 0, 0) };
            foreach (var v in look.Newest.Take(14))
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                g.Children.Add(Ui.Text(v.Title + "   " + v.Name, fg: Ui.Ink));
                var ver = Ui.Text(v.Version.ToString(), "faint");
                Grid.SetColumn(ver, 1);
                g.Children.Add(ver);
                list.Children.Add(g);
            }
            if (look.Newest.Count > 14) list.Children.Add(Ui.Text(L.T(" 외 ") + (look.Newest.Count - 14) + L.T("개"), "faint"));
            panel.Children.Add(new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 1), Padding = new Thickness(0, 8), Child = list });
            panel.Children.Add(Ui.Text(L.T("목록에는 패키지의 주소만 들어 있습니다. 패키지는 설치할 때 받아서 검사합니다. 이 앱의 목록에만 추가하고, VCC 설정은 바꾸지 않습니다."), "faint", wrap: true));
            var foot = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Ui.Button(L.T("취소"), "ghost");
            var add = Ui.Button(L.T("추가"), "primary");   // not the default: adding a repository is a deliberate click
            cancel.Click += (_, _) => overlay.Close(0);
            add.Click += (_, _) => overlay.Close(1);
            foot.Children.Add(cancel);
            foot.Children.Add(add);
            if (await overlay.Show(panel, 620, foot) != 1) return;
            try { OwnRepos.Add(paths, url, look.Repo.Name, bytes); }
            catch (Exception e) { await Dialogs.Message(overlay, L.T("추가하지 못했습니다"), new[] { e.Message }); return; }
            Toast(L.T("저장소를 추가했습니다: ") + name);
            await LoadAll(current?.Path);
        }

        async Task RemoveRepo(Repository r)
        {
            if (busy || !r.Own) return;
            if (!await Dialogs.Confirm(overlay, RepoName(r) + L.T(" 저장소를 뺄까요?"),
                    L.T("이 앱의 저장소 목록에서만 뺍니다. 이 저장소에서 설치한 패키지는 프로젝트에 그대로 남지만, 이 저장소에서 업데이트를 받을 수는 없게 됩니다."), L.T("빼기"), danger: true))
                return;
            OwnRepos.Remove(paths, r.Url);
            Toast(L.T("저장소를 뺐습니다: ") + RepoName(r));
            await LoadAll(current?.Path);
        }

        async Task RefreshListings()
        {
            if (busy) return;
            busy = true;
            try
            {
                using var stop = new CancellationTokenSource();
                overlay.Progress(L.T("저장소 목록 받는 중"), L.T("https로만 받고, 이 앱의 폴더에 저장합니다. VCC의 파일은 바꾸지 않습니다."), stop.Cancel);
                var repos = cat.Repos.Where(r => !string.IsNullOrEmpty(r.Url)).ToList();
                await Stoppable(() => { Listings.Refresh(paths, repos, s => Dispatcher.UIThread.Post(() => overlay.ProgressLine(s)), null, stop.Token); return true; }, stop.Token);
                overlay.Close(1);
                Toast(L.T("저장소 목록을 새로 받았습니다."));
            }
            catch (OperationCanceledException) { Toast(L.T("목록 받기를 멈췄습니다. 그 전에 다 받은 목록만 새것으로 바뀌었습니다.")); }
            catch (Exception e)
            {
                await Dialogs.Message(overlay, L.T("목록을 받지 못했습니다"), new[] { e.Message });
            }
            finally
            {
                if (!overlay.Asking) overlay.Close(0);
                busy = false;
                await LoadAll(current?.Path);
            }
        }

        async Task HideProject(ProjectState p)
        {
            if (busy || overlay.Asking) return;
            if (!await Dialogs.Confirm(overlay, p.Name + L.T("을(를) 목록에서 뺄까요?"),
                    L.T("이 앱의 목록에서만 뺍니다. 프로젝트 폴더와 VCC의 목록은 그대로입니다. '프로젝트 추가'로 다시 넣을 수 있습니다."), L.T("빼기")))
                return;
            Projects.Hide(paths, p.Path);
            Toast(L.T("목록에서 뺐습니다: ") + p.Name);
            current = null;
            expanded = null;
            await LoadAll(null);
        }

        async Task BackupProject(ProjectState p)
        {
            if (busy || overlay.Asking) return;
            var startAt = Folders.Backups(paths);
            var start = Directory.Exists(startAt) ? await StorageProvider.TryGetFolderFromPathAsync(startAt) : null;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = L.T("백업 파일 저장"),
                SuggestedStartLocation = start,
                SuggestedFileName = p.Name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".zip",
                DefaultExtension = "zip",
                ShowOverwritePrompt = true,
                FileTypeChoices = new[] { new FilePickerFileType("zip") { Patterns = new[] { "*.zip" } } },
            });
            var zip = file?.TryGetLocalPath();
            if (string.IsNullOrEmpty(zip)) return;
            var problem = ProjectBackup.TargetProblem(p.Path, zip);
            if (problem != null) { await Dialogs.Message(overlay, L.T("백업을 만들 수 없습니다"), new[] { problem }); return; }
            Folders.SetBackups(paths, Path.GetDirectoryName(zip));

            busy = true;
            try
            {
                using var stop = new CancellationTokenSource();
                overlay.Progress(L.T("백업 만드는 중"), L.T("Library, Temp, Logs 폴더는 Unity가 다시 만들기 때문에 넣지 않습니다. 프로젝트는 바꾸지 않습니다."), stop.Cancel);
                var last = DateTime.MinValue;
                ProjectBackup.Result r;
                try
                {
                    r = await Stoppable(() => ProjectBackup.Make(p.Path, zip, (done, all) =>
                    {
                        if ((DateTime.UtcNow - last).TotalMilliseconds < 100 && done < all) return;
                        last = DateTime.UtcNow;
                        double f = all > 0 ? (double)done / all : 1;
                        var line = (done >> 20) + " / " + Math.Max(1, all >> 20) + " MB  (" + (int)Math.Round(100 * f) + "%)";
                        Dispatcher.UIThread.Post(() => { overlay.ProgressPart(1, 1, f); overlay.ProgressLine(line); });
                    }, stop.Token), stop.Token);
                }
                catch (OperationCanceledException) { overlay.Close(0); Toast(L.T("백업을 멈췄습니다.")); return; }
                overlay.Close(0);
                var mb = r.Bytes < 1048576 ? Math.Max(1, (r.Bytes + 512) / 1024) + " KB" : (r.Bytes / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
                Toast(L.T("백업을 만들었습니다: ") + Path.GetFileName(zip) + "  (" + L.T("파일 ") + r.Files + L.T("개") + ", " + mb + ")");
                if (r.Links > 0)
                    await Dialogs.Message(overlay, L.T("백업을 만들었습니다"), new[] { L.T("바로가기 링크(정션) ") + r.Links + L.T("개는 프로젝트 밖을 가리킬 수 있어서 넣지 않았습니다.") });
            }
            catch (Exception e)
            {
                overlay.Close(0);
                await Dialogs.Message(overlay, L.T("백업을 만들지 못했습니다"), new[] { e.Message });
            }
            finally { busy = false; RenderAll(); }
        }

        async Task ChooseAdd()
        {
            if (busy || overlay.Asking) return;
            var body = new StackPanel { Spacing = 8 };
            body.Children.Add(Ui.Text(L.T("프로젝트 추가"), "head"));
            body.Children.Add(Ui.Text(L.T("새 VRChat 프로젝트를 만들거나, 컴퓨터에 있는 Unity 프로젝트를 목록에 추가합니다."), "sub", wrap: true));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            var no = Ui.Button(L.T("취소"), "ghost");
            var have = Ui.Button(L.T("있는 프로젝트 추가"), "ghost");
            var mk = Ui.Button(L.T("새 프로젝트 만들기"), "primary");
            no.Click += (_, _) => overlay.Close(0);
            have.Click += (_, _) => overlay.Close(1);
            mk.Click += (_, _) => overlay.Close(2);
            row.Children.Add(no);
            row.Children.Add(have);
            row.Children.Add(mk);
            var a = await overlay.Show(body, 520, row);
            if (a == 1) await AddProject();
            else if (a == 2) await CreateProject();
        }


        async Task CreateProject()
        {
            if (busy || overlay.Asking) return;
            string name = "", parent = Folders.NewProjects(paths);
            var kind = NewProject.Kind.World;
            while (true)
            {
                var box = new TextBox { Text = name, Watermark = L.T("프로젝트 이름"), MinWidth = 460 };
                var world = new RadioButton { Content = L.T("월드"), GroupName = "newkind", IsChecked = kind == NewProject.Kind.World };
                var avatar = new RadioButton { Content = L.T("아바타"), GroupName = "newkind", IsChecked = kind == NewProject.Kind.Avatar };
                var body = new StackPanel { Spacing = 8 };
                body.Children.Add(Ui.Text(L.T("새 프로젝트 만들기"), "head"));
                body.Children.Add(Ui.Text(L.T("VRChat SDK는 프로젝트를 만든 뒤에 다른 패키지처럼 검사하고 설치합니다."), "sub", wrap: true));
                var kinds = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(0, 4, 0, 0) };
                kinds.Children.Add(world);
                kinds.Children.Add(avatar);
                body.Children.Add(kinds);
                body.Children.Add(box);
                var whereRow = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
                var change = Ui.Button(L.T("바꾸기"), "link");
                DockPanel.SetDock(change, Dock.Right);
                whereRow.Children.Add(change);
                var where = Ui.Text(L.T("위치: ") + parent, "faint");
                where.TextTrimming = TextTrimming.PrefixCharacterEllipsis;  // the end of a path says the most
                change.Margin = new Thickness(12, 0, 0, 0);
                whereRow.Children.Add(where);
                body.Children.Add(whereRow);
                change.Click += async (_, _) =>
                {
                    var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("새 프로젝트를 둘 폴더 고르기"), AllowMultiple = false });
                    var f = picked.FirstOrDefault()?.TryGetLocalPath();
                    if (!string.IsNullOrEmpty(f)) { parent = f; where.Text = L.T("위치: ") + parent; }
                };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
                var no = Ui.Button(L.T("취소"), "ghost");
                var go = Ui.Button(L.T("만들기"), "primary");
                go.IsDefault = true;
                no.Click += (_, _) => overlay.Close(0);
                go.Click += (_, _) => overlay.Close(1);
                row.Children.Add(no);
                row.Children.Add(go);
                var shown = overlay.Show(body, 560, row);
                Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Input);
                var answer = await shown;
                name = box.Text ?? "";
                kind = avatar.IsChecked == true ? NewProject.Kind.Avatar : NewProject.Kind.World;
                if (answer != 1) return;
                var problem = NewProject.NameProblem(name);
                if (problem == null && Directory.Exists(Path.Combine(parent, name))) problem = L.T("같은 이름의 폴더가 이미 있습니다: ") + Path.Combine(parent, name);
                if (problem == null) break;
                await Dialogs.Message(overlay, L.T("만들 수 없습니다"), new[] { problem });
            }

            NewProject.Made made;
            try
            {
                string unity = null;
                if (NewProject.Template(paths, kind) == null)
                    unity = (await Task.Run(() => UnityEditors.All(paths))).Select(e => e.Version).Where(v => v.StartsWith("2022.3.")).OrderByDescending(v => v, Comparer<string>.Create(CompareUnity)).FirstOrDefault();
                var k = kind; var pa = parent; var na = name;
                made = await Task.Run(() => NewProject.Create(paths, k, pa, na, unity));
                Folders.SetNewProjects(paths, parent);
            }
            catch (Exception e)
            {
                await Dialogs.Message(overlay, L.T("프로젝트를 만들지 못했습니다"), new[] { e.Message });
                return;
            }
            Projects.Add(paths, made.Path);
            page = Page.Installed;
            expanded = null;
            await LoadAll(made.Path);
            Toast(L.T("프로젝트를 만들었습니다: ") + name + (made.FromTemplate ? "" : L.T("  (VCC 템플릿이 없어 기본 설정으로 만들었습니다. 나머지 설정은 Unity가 처음 열 때 만듭니다.)")));
            var sdk = NewProject.Sdk(kind);
            if (cat.Versions(sdk).Any())
                await Install(new Dictionary<string, SemVer>(StringComparer.Ordinal) { [sdk] = null }, L.T("새 프로젝트에 SDK 설치: "));
            else
                await Dialogs.Message(overlay, L.T("SDK를 찾지 못했습니다"), new[] { L.T("저장소 목록에 VRChat SDK가 없습니다. '목록 새로 고침' 뒤에 '추가하기'에서 설치하세요.") });
        }

        /// <summary>2022.3.22f1 against 2022.3.9f1, by numbers.</summary>
        static int CompareUnity(string a, string b)
        {
            var x = System.Text.RegularExpressions.Regex.Matches(a, @"\d+").Select(m => int.Parse(m.Value)).ToArray();
            var y = System.Text.RegularExpressions.Regex.Matches(b, @"\d+").Select(m => int.Parse(m.Value)).ToArray();
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++) if (x[i] != y[i]) return x[i].CompareTo(y[i]);
            return x.Length.CompareTo(y.Length);
        }

        async Task AddProject()
        {
            if (busy || overlay.Asking) return;
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("Unity 프로젝트 폴더 고르기"), AllowMultiple = false });
            var folder = picked.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrEmpty(folder)) return;
            if (!ProjectState.Load(folder).Exists) { await Dialogs.Message(overlay, L.T("Unity 프로젝트가 아닙니다"), new[] { L.T("Assets와 Packages 폴더가 있는 Unity 프로젝트 폴더를 고르세요.") }); return; }
            Projects.Add(paths, folder);
            page = Page.Installed;
            expanded = null;
            await LoadAll(folder);
        }
    }
}
