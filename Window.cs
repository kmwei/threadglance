using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Windows.Shapes;
using Screen = System.Windows.Forms.Screen;

[assembly: System.Reflection.AssemblyTitle("ThreadGlance")]
[assembly: System.Reflection.AssemblyVersion("1.1.1.0")]

namespace ThreadGlance
{
    public sealed partial class Glance : Window
    {
        readonly bool demo;
        readonly Prefs prefs;
        CodexMonitor monitor;
        readonly DispatcherTimer poll = new DispatcherTimer();
        readonly DispatcherTimer transient = new DispatcherTimer();
        readonly StackPanel host = new StackPanel();
        readonly StackPanel list = new StackPanel();
        readonly TextBlock count = new TextBlock();
        readonly TextBlock warning = new TextBlock();
        readonly ScrollViewer viewer = new ScrollViewer();
        readonly Border shell = new Border();
        readonly Grid header = new Grid();
        List<Entry> rows = new List<Entry>();
        bool reading, closing, moving, stale;
        string viewKey = null;
        Grid handle;
        Button pin, fold;
        string ink, muted, paper, hover, accent, soft, line;
        const double PaddingSize = 12, CompactWidth = 284, OriginalWidth = 366;
        const string PinIcon = "M7,3 H17 M9,3 L8,11 L5,14 V15 H19 V14 L16,11 L15,3 M12,15 V21";
        const string External = "M6 18 L18 6 M7 6 H18 V17";
        const string Collapse = "M6 15 L12 9 L18 15";
        const string Expand = "M6 9 L12 15 L18 9";
        const string ExitIcon = "M6 6 L18 18 M6 18 L18 6";
        const string Dots = "M5 12 L5.25 12 M12 12 L12.25 12 M19 12 L19.25 12";

        static SolidColorBrush ColorOf(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        static TextBlock Label(string text, string color, double size, bool bold)
        {
            return new TextBlock { Text = text, Foreground = ColorOf(color), FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        }

        static Viewbox Symbol(string path, string color, double size)
        {
            var canvas = new Canvas { Width = 24, Height = 24 };
            var shape = new Path { Data = Geometry.Parse(path), Stroke = ColorOf(color), StrokeThickness = path == Dots ? 3.6 : 2,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            canvas.Children.Add(shape);
            return new Viewbox { Child = canvas, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        }

        static StackPanel Inline(params UIElement[] nodes)
        {
            var group = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var n in nodes) group.Children.Add(n);
            return group;
        }

        static void Place(Grid grid, UIElement child, int column)
        {
            Grid.SetColumn(child,column);
            grid.Children.Add(child);
        }

        static ControlTemplate FlatButton()
        {
            // The fixed template is local. User-supplied titles only enter plain TextBlocks.
            return (ControlTemplate)XamlReader.Parse(
                @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>
                <Border x:Name='Surface' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' CornerRadius='9'
                  Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='0'
                  Padding='{TemplateBinding Padding}'>
                  <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/>
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{Binding Tag,RelativeSource={RelativeSource TemplatedParent}}'/></Trigger>
                  <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Surface' Property='BorderThickness' Value='1'/></Trigger>
                  <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Opacity' Value='0.64'/></Trigger>
                </ControlTemplate.Triggers></ControlTemplate>");
        }

        readonly ControlTemplate buttonTemplate = FlatButton();
        Button ActionButton(string code, string tip, object content, double width, Action action)
        {
            var btn = new Button { Template = buttonTemplate, Content = content, ToolTip = tip, Width = width, Height = 29,
                Cursor = Cursors.Hand, Background = Brushes.Transparent, BorderBrush = ColorOf(accent), Tag = ColorOf(hover),
                HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(0),
                Margin = new Thickness(prefs.Compact ? 1 : 2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(btn,tip);
            AutomationProperties.SetAutomationId(btn, code);
            btn.Click += delegate { action(); };
            return btn;
        }

        void DrawHeader()
        {
            paper = prefs.Dark ? "#1C2028" : "#FFFFFF";
            ink = prefs.Dark ? "#F4F6FA" : "#1D2635";
            muted = prefs.Dark ? "#B0BAC9" : "#596678";
            accent = isChat ? (prefs.Dark ? "#A0B8FF" : "#3459AD") : (prefs.Dark ? "#65E3C1" : "#047860");
            soft = isChat ? (prefs.Dark ? "#253658" : "#E9EFFF") : (prefs.Dark ? "#163B36" : "#E2F7F0");
            line = prefs.Dark ? "#343B48" : "#E5EAF0";
            hover = prefs.Dark ? "#313A46" : "#EEF3F7";
            shell.Background = ColorOf(paper);
            shell.BorderBrush = ColorOf(line);
            header.Children.Clear();
            if (count.Parent != null) ((Panel)count.Parent).Children.Remove(count);
            if (handle != null) handle.Children.Clear();
            handle = new Grid { Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
                ToolTip = "拖动这里移动浮窗，双击收起或展开" };
            handle.MouseLeftButtonDown += (s,e) =>
            {
                if (e.ClickCount == 2) { ToggleFold(); return; }
                moving = true;
                try { DragMove(); } catch (InvalidOperationException) {}
                finally {
                    moving = false;
                    if (isChat) prefs.Docked = false;
                    Clamp(); Save(); PositionCompanion();
                }
            };
            var logo = new Border { CornerRadius = new CornerRadius(7), Width = 24, Height = 24,
                Background = ColorOf(prefs.Dark ? "#A3EFD5" : "#123E36"), Margin = new Thickness(0, 0, 8, 0),
                Child = Symbol("M2 13 H7 L10 5 L14 19 L17 11 H22",prefs.Dark ? "#133C35" : "#AFF8CD",18) };
            if (isChat)
            {
                logo.Background = ColorOf(prefs.Dark ? "#B7CAFF" : "#304F9A");
                logo.Child = Symbol(Bubble, prefs.Dark ? "#213451" : "#FFFFFF", 16);
            }
            var brand = Label(isChat ? "最近聊天" : "Codex",ink,isChat ? 14 : 15,true);
            brand.FontFamily = new FontFamily("Segoe UI");
            count.Margin = new Thickness(6, 1, 0, 0);
            count.FontSize = 12;
            count.VerticalAlignment = VerticalAlignment.Center;
            if (prefs.Compact)
            {
                logo.Width = logo.Height = 20;
                logo.Margin = new Thickness(0,0,5,0);
                logo.CornerRadius = new CornerRadius(6);
                var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                count.Margin = new Thickness(0);
                caption.Children.Add(brand);
                caption.Children.Add(count);
                handle.Children.Add(Inline(logo, caption));
            }
            else handle.Children.Add(Inline(logo,brand,count));
            header.Margin = prefs.Compact ? new Thickness(8,0,4,0) : new Thickness(12,0,7,0);
            viewer.Margin = prefs.Compact ? new Thickness(5,0,5,7) : new Thickness(7,0,7,7);
            handle.ClipToBounds = true;
            Place(header,handle,0);
            pin = ActionButton("Pin","置顶",null,prefs.Compact ? 60 : 68,delegate{
                Topmost = !Topmost;
                prefs.Pinned = Topmost;
                UpdateButtons();
                Save();
            });
            fold = ActionButton("Fold","收起",null,prefs.Compact ? 24 : 28,ToggleFold);
            var close = ActionButton("Close", isChat ? "隐藏最近聊天" : "退出浮窗", Symbol(ExitIcon,muted,16),24,
                delegate { if (isChat) primary.ToggleChats(); else Close(); });
            if (isChat)
            {
                searchButton = ActionButton("Search","搜索聊天",Symbol(Magnify,muted,17),27, ToggleSearch);
                Place(header,Inline(searchButton,pin,fold,close),1);
                ResetSearchStyle();
            }
            else
            {
                var menu = ActionButton("Options","显示选项",Symbol(Dots,muted,17),24,Menu);
                chatButton = ActionButton("Chats","打开最近聊天",Symbol(Bubble,muted,17),prefs.Compact ? 25 : 27,ToggleChats);
                Place(header,Inline(chatButton, pin, fold, menu, close),1);
                MarkChatButton();
            }
            warning.Foreground = ColorOf(prefs.Dark ? "#FFC69F" : "#9D4316");
            UpdateButtons();
            viewKey = null;
            Render();
        }

        void UpdateButtons()
        {
            string color = Topmost ? accent : muted;
            var caption = Label(Topmost ? "已置顶" : "置顶",color,12,true);
            caption.Margin = new Thickness(3,0,0,0);
            pin.Content = Inline(Symbol(PinIcon,color,15),caption);
            pin.Background = ColorOf(Topmost ? soft : hover);
            pin.ToolTip = Topmost ? "取消置顶" : "保持在其他窗口上方";
            AutomationProperties.SetName(pin, Topmost ? "已置顶，单击取消" : "置顶");
            fold.Content = Symbol(prefs.Folded ? Expand : Collapse,muted,16);
            fold.ToolTip = prefs.Folded ? "展开任务" : "收起任务";
            AutomationProperties.SetName(fold,(string)fold.ToolTip);
            viewer.Visibility = prefs.Folded ? Visibility.Collapsed : Visibility.Visible;
            if (isChat)
            {
                AutomationProperties.SetName(fold,prefs.Folded ? "展开聊天" : "收起聊天");
                fold.ToolTip = AutomationProperties.GetName(fold);
                searchHost.Visibility = searching && !prefs.Folded ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        void ToggleFold()
        {
            prefs.Folded = !prefs.Folded;
            if (prefs.Folded) { warning.Visibility = Visibility.Collapsed; Keyboard.ClearFocus(); }
            UpdateButtons();
            Save();
            Dispatcher.BeginInvoke(new Action(Clamp),DispatcherPriority.Loaded);
        }

        void Menu()
        {
            var m = new ContextMenu();
            var active = new MenuItem { Header = "只显示运行中和待处理", IsCheckable = true, IsChecked = prefs.ActiveOnly };
            active.Click += delegate { prefs.ActiveOnly = active.IsChecked; Render(); Save(); };
            m.Items.Add(active);
            var compact = new MenuItem { Header = "紧凑宽度", IsCheckable = true, IsChecked = prefs.Compact };
            AutomationProperties.SetAutomationId(compact,"Compact");
            compact.Click += delegate {
                ResizePanel(compact.IsChecked);
                companion.ResizePanel(compact.IsChecked);
                PositionCompanion();
                Save(); companion.Save();
            };
            m.Items.Add(compact);
            var dark = new MenuItem { Header = "深色外观", IsCheckable = true, IsChecked = prefs.Dark };
            dark.Click += delegate {
                prefs.Dark = dark.IsChecked; DrawHeader(); Save();
                companion.prefs.Dark = prefs.Dark; companion.DrawHeader(); companion.Save();
            };
            m.Items.Add(dark);
            var docking = new MenuItem { Header = "聊天窗跟随项目窗", IsCheckable = true, IsChecked = companion.prefs.Docked };
            docking.Click += delegate {
                companion.prefs.Docked = docking.IsChecked;
                if (docking.IsChecked && !companion.IsVisible) ToggleChats();
                PositionCompanion(); companion.Save();
            };
            m.Items.Add(docking);
            var reset = new MenuItem { Header = "移到主屏右上角" };
            reset.Click += delegate {
                ResetPosition(); companion.prefs.Docked = true;
                if (!companion.IsVisible) ToggleChats();
                PositionCompanion(); Save(); companion.Save();
            };
            m.Items.Add(reset);
            m.PlacementTarget = header;
            m.IsOpen = true;
        }

        static bool Active(Entry row) { return row.State == "running" || row.State == "waiting"; }

        string StateLabel(Entry row)
        {
            if (stale) return "待刷新";
            switch (row.State)
            {
                case "running": return "运行中";
                case "waiting": return "待处理";
                case "done": return "已完成";
                case "stopped": return "已中断";
                case "idle": return "空闲";
                default: return "未确认";
            }
        }

        static string OneLine(string value, string fallback)
        {
            if (String.IsNullOrWhiteSpace(value)) return fallback;
            return value.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ').Trim();
        }

        Button TaskButton(Entry entry, int index)
        {
            string id = entry.Id;
            string project = OneLine(entry.Project,"本地项目");
            string title = OneLine(entry.Title,"未命名对话");
            string state = StateLabel(entry);
            var fg = stale ? muted : entry.State == "running" ? accent :
                entry.State == "waiting" ? (prefs.Dark ? "#FFCD7B" : "#935708") :
                entry.State == "stopped" ? (prefs.Dark ? "#FF998D" : "#B54436") : muted;

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition());
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0,0,prefs.Compact ? 3 : 9,0) };
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var badge = new Ellipse { Width = 7, Height = 7, Fill = ColorOf(fg),
                Margin = new Thickness(8, 1, 5, 0), Opacity = Active(entry) ? 1 : .58 };
            Place(top, Label(project,ink,14,true), 0);
            Place(top, Inline(badge,Label(state,fg,12,Active(entry))), 1);
            names.Children.Add(top);
            var subtitle = Label(title,muted,12.5,false);
            subtitle.Margin = new Thickness(0,3,0,0);
            names.Children.Add(subtitle);
            Place(body,names,0);
            Place(body,Symbol(External,Active(entry) ? accent : muted,16),1);
            var hint = Label(title,ink,13,false);
            hint.MaxWidth = 340;
            hint.TextWrapping = TextWrapping.Wrap;
            var btn = ActionButton("Task"+index, "打开对话 · " + project + " · " + title + " · " + state,
                body, Double.NaN, delegate
                {
                    if (demo) { Notice("这是演示数据，未打开对话。"); return; }
                    try { Jump.Open(id); }
                    catch (InvalidOperationException) { Notice("请将 Codex 桌面端设为 codex 链接的默认应用。"); }
                    catch (Exception) { Notice("打开失败，请检查 Codex 是否可用。"); }
                });
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.Height = 61;
            btn.Padding = prefs.Compact ? new Thickness(8,6,6,6) : new Thickness(11,6,10,6);
            btn.Margin = new Thickness(0,1,0,1);
            if (Active(entry) && !stale)
            {
                btn.Background = ColorOf(entry.State == "waiting" ? (prefs.Dark ? "#3B3325" : "#FFF6E4") :
                    (prefs.Dark ? "#19312F" : "#F0FAF6"));
                btn.Tag = ColorOf(entry.State == "waiting" ? hover : soft);
            }
            btn.ToolTip = new ToolTip { Content = hint, Background = ColorOf(paper), BorderBrush = ColorOf(line) };
            ToolTipService.SetInitialShowDelay(btn,650);
            return btn;
        }

        void Render()
        {
            if (isChat) { RenderChats(); return; }
            int live = rows.Count(x => x.State == "running");
            int waiting = rows.Count(x => x.State == "waiting");
            count.Text = stale ? "同步暂停" : demo ? "演示" : waiting > 0 ? waiting + " 待处理" :
                         live > 0 ? live + " 运行中" : "空闲";
            count.Foreground = ColorOf(stale || live + waiting == 0 ? muted : accent);
            var visible = rows.Where(x => !prefs.ActiveOnly || Active(x)).ToList();
            // Keep button identity stable across timer ticks, including keyboard focus.
            string signature = (stale ? "s" : "v") + prefs.ActiveOnly +
                String.Join("\u0001",visible.Select(x => x.Id+"\0"+x.Project+"\0"+x.Title+"\0"+x.State));
            if (signature == viewKey) return;
            if (Mouse.LeftButton == MouseButtonState.Pressed && list.IsMouseOver) return;
            viewKey = signature;
            list.Children.Clear();
            if (visible.Count == 0)
            {
                var empty = Label(stale ? "暂时读不到任务，正在重试" : prefs.ActiveOnly ?
                    "暂时没有活跃任务" : "暂无对话，请在 Codex 中打开一个项目",muted,13,false);
                empty.Margin = new Thickness(14,10,10,16);
                list.Children.Add(empty);
            }
            else for (int j = 0; j < visible.Count; j++) list.Children.Add(TaskButton(visible[j],j));
            if (!list.IsMouseOver) viewer.ScrollToTop();
            Dispatcher.BeginInvoke(new Action(Clamp),DispatcherPriority.Loaded);
        }

        void Poll()
        {
            if (reading || closing || demo) return;
            reading = true;
            bool needLocal = companion != null && companion.IsVisible && companion.sidebarRows == null;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<Entry> fresh = null, recent = null;
                try
                {
                    if (monitor == null) monitor = new CodexMonitor();
                    fresh = monitor.Read();
                }
                catch (Exception) { /* Never log personal data. The other panel can still refresh. */ }
                if (needLocal && monitor != null)
                {
                    try { recent = monitor.ReadRecent(); }
                    catch (Exception) { /* The chat panel will retry independently. */ }
                }
                if (!Dispatcher.HasShutdownStarted)
                    Dispatcher.BeginInvoke(new Action(delegate {
                        reading = false;
                        if (closing) return;
                        stale = fresh == null;
                        if (fresh != null) rows = fresh;
                        if (needLocal && companion != null && companion.sidebarRows == null)
                            companion.UseLocal(recent);
                        Render();
                    }));
            });
        }

        void Save()
        {
            if (demo || !IsLoaded) return;
            prefs.Left = Left; prefs.Top = Top;
            if (!prefs.Save(settingsPath) && !closing) Notice("窗口偏好暂时无法写入。");
        }

        void Notice(string message)
        {
            warning.Text = message;
            warning.Visibility = Visibility.Visible;
            transient.Stop(); transient.Start();
        }

        void ResizePanel(bool compact)
        {
            double width = compact ? CompactWidth : OriginalWidth;
            double delta = Width - width;
            bool attached = isChat && prefs.Docked;
            bool alignRight = false;
            if (!attached && IsVisible)
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                var target = HwndSource.FromHwnd(hwnd);
                if (target != null && target.CompositionTarget != null)
                {
                    var area = Screen.FromHandle(hwnd).WorkingArea;
                    var center = new Point(area.Left + area.Width / 2.0, area.Top);
                    alignRight = Left + Width / 2 > target.CompositionTarget.TransformFromDevice.Transform(center).X;
                }
            }
            prefs.Compact = compact;
            Width = width;
            if (alignRight) Left += delta;
            DrawHeader();
            UpdateLayout();
            if (!attached) Clamp();
        }

        void ResetPosition()
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - Width - 10;
            Top = area.Top + 10;
        }

        void Clamp()
        {
            if (!IsLoaded || moving || closing || !IsVisible) return;
            var h = new WindowInteropHelper(this).Handle;
            var target = HwndSource.FromHwnd(h);
            if (target == null || target.CompositionTarget == null) return;
            var transform = target.CompositionTarget.TransformFromDevice;
            var area = Screen.FromHandle(h).WorkingArea;
            var a = transform.Transform(new Point(area.Left,area.Top));
            var b = transform.Transform(new Point(area.Right,area.Bottom));
            Left = Math.Max(a.X, Math.Min(Left,b.X - ActualWidth));
            Top = Math.Max(a.Y, Math.Min(Top,b.Y - ActualHeight));
        }

        Glance(bool demoMode, Glance parent = null)
        {
            primary = parent;
            isChat = parent != null;
            demo = demoMode;
            settingsPath = isChat ? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Prefs.SettingsFile),"chats.txt") : Prefs.SettingsFile;
            prefs = demo ? new Prefs() : Prefs.Load(settingsPath);
            if (isChat)
            {
                prefs.Dark = parent.prefs.Dark;
                prefs.Compact = parent.prefs.Compact;
                if (!demo && !System.IO.File.Exists(settingsPath)) prefs.Pinned = parent.prefs.Pinned;
            }

            Title = (isChat ? "ThreadGlance Chats" : "ThreadGlance") + (demo ? " Demo" : "");
            Width = prefs.Compact ? CompactWidth : OriginalWidth;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Background = Brushes.Transparent;
            ShowInTaskbar = !isChat;
            ShowActivated = false;
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            UseLayoutRounding = true;
            Topmost = prefs.Pinned;
            if (Double.IsNaN(prefs.Left) || Double.IsNaN(prefs.Top)) ResetPosition();
            else
            {
                Left = prefs.Left; Top = prefs.Top;
                // Earlier versions saved a left coordinate for a fixed 366 DIP panel.
                // Keep its right inset when migrating a panel parked at the right edge.
                if (!prefs.HasWidthPreference && prefs.Compact &&
                    Math.Abs(SystemParameters.WorkArea.Right - (Left + OriginalWidth)) < 120)
                    Left += OriginalWidth - Width;
            }
            shell.BorderThickness = new Thickness(1);
            shell.CornerRadius = new CornerRadius(17);
            shell.Margin = new Thickness(PaddingSize);
            shell.Effect = new DropShadowEffect { BlurRadius = 16, Opacity = .18, ShadowDepth = 3, Direction = 270,
                Color = Color.FromRgb(20,31,44) };
            shell.Child = host;
            Content = shell;
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Height = 49;
            host.Children.Add(header);
            if (isChat) InitSearch();
            viewer.Content = list;
            // Use a thin thumb so the native scrollbar doesn't crowd the task labels.
            var trackStyle = (Style)XamlReader.Parse(
                @"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollBar'>
                <Setter Property='Width' Value='8'/>
                <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
                <Track Name='PART_Track' IsDirectionReversed='True' Orientation='Vertical' Margin='2,4,0,4'>
                  <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/></Track.DecreaseRepeatButton>
                  <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>
                  <Track.Thumb><Thumb MinHeight='18'><Thumb.Template>
                  <ControlTemplate TargetType='Thumb'><Border Background='#8093A2AF' CornerRadius='3' Margin='1,0'/></ControlTemplate>
                  </Thumb.Template></Thumb></Track.Thumb>
                </Track></ControlTemplate></Setter.Value></Setter></Style>");
            viewer.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), trackStyle);
            viewer.MaxHeight = 252;
            viewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            viewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            host.Children.Add(viewer);
            warning.Margin = new Thickness(16,4,16,11);
            warning.FontSize = 12;
            warning.TextWrapping = TextWrapping.Wrap;
            warning.Visibility = Visibility.Collapsed;
            host.Children.Add(warning);
            if (isChat && demo) InitMockChats();
            if (!isChat && demo)
            {
                rows.Add(new Entry { Id="1", Project="日程拼合",Title="检查跨天行程里的时间冲突",State="running" });
                rows.Add(new Entry { Id="2", Project="个人网站",Title="替换首页封面，调整手机排版",State="running" });
                rows.Add(new Entry { Id="3", Project="旅行手册",Title="确认行程单的打印尺寸",State="waiting" });
                rows.Add(new Entry { Id="4", Project="字幕合缝",Title="验证多语言字幕的时间轴",State="done" });
            }
            DrawHeader();
            transient.Interval = TimeSpan.FromSeconds(4);
            transient.Tick += delegate { transient.Stop(); warning.Visibility = Visibility.Collapsed; };
            poll.Interval = TimeSpan.FromSeconds(2);
            poll.Tick += delegate { Poll(); };
            Loaded += delegate {
                Clamp();
                if (isChat) return;
                companion = new Glance(demo,this);
                if (!companion.prefs.Hidden) ShowChats();
                MarkChatButton();
                if (!demo) { Poll(); poll.Start(); }
            };
            if (!isChat) LocationChanged += delegate { PositionCompanion(); };
            SizeChanged += delegate { PositionCompanion(); };
            Closing += (s,e) => {
                if (isChat && !primary.closing)
                {
                    e.Cancel = true;
                    Dispatcher.BeginInvoke(new Action(delegate { if (!primary.closing && IsVisible) primary.ToggleChats(); }));
                    return;
                }
                closing = true; poll.Stop(); transient.Stop();
                if (feed != null) feed.Dispose();
                if (companion != null) companion.Close();
                Save();
            };
        }

        void Reveal()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Show(); Activate(); Clamp(); PositionCompanion();
            if (companion != null && !companion.IsVisible) ToggleChats();
            else if (companion != null && !companion.Topmost) companion.Activate();
        }

        [STAThread]
        public static void Main(string[] args)
        {
            bool demo = args.Length == 1 && args[0] == "--demo";
            string channel = @"Local\ThreadGlance.Reveal." + (demo ? "Demo" : "App");
            bool owner;
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, channel, out owner))
            {
                if (!owner) { signal.Set(); return; }
                var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                var window = new Glance(demo);
                var listener = ThreadPool.RegisterWaitForSingleObject(signal, delegate {
                    if (!window.Dispatcher.HasShutdownStarted)
                        window.Dispatcher.BeginInvoke(new Action(window.Reveal));
                }, null, Timeout.Infinite, false);
                try { application.Run(window); }
                finally { listener.Unregister(null); }
            }
        }
    }
}
