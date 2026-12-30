// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;

namespace ThreadGlance
{
    public sealed partial class Glance
    {
        const string Bubble = "M6,4 H18 Q21,4 21,7 V14 Q21,17 18,17 H11 L5,21 V17 Q3,17 3,14 V7 Q3,4 6,4 Z M8,9 H16 M8,12 H13";
        const string Magnify = "M17 10 A7 7 0 1 1 3 10 A7 7 0 1 1 17 10 M15 15 L21 21";
        const string Arrow = "M9 6 L15 12 L9 18";
        readonly bool isChat;
        readonly string settingsPath;
        readonly Glance primary;
        Glance companion;
        ChatFeed feed;
        Button chatButton, searchButton;
        Border searchHost;
        TextBox query;
        bool searching, placing, synced;
        List<SidebarRow> sidebarRows;
        List<Entry> localRows = new List<Entry>();
        List<Choice> displayed = new List<Choice>();
        string lastOpened, pendingKey;
        bool currentKnown;

        sealed class Choice
        {
            public string Key, Title, Detail;
            public SidebarRow Sidebar;
            public Entry Local;
            public bool Selected;
        }

        void MarkChatButton()
        {
            if (chatButton == null) return;
            bool on = companion != null && companion.IsVisible;
            chatButton.Background = on ? ColorOf(soft) : Brushes.Transparent;
            chatButton.Content = Symbol(Bubble,on ? accent : muted,17);
            chatButton.ToolTip = on ? "隐藏最近聊天" : "打开最近聊天";
            AutomationProperties.SetName(chatButton,(string)chatButton.ToolTip);
        }

        void ToggleChats()
        {
            if (companion == null) return;
            if (companion.IsVisible)
            {
                companion.prefs.Hidden = true;
                if (companion.feed != null) companion.feed.Pause(true);
                companion.Hide();
                if (companion.searching) companion.ToggleSearch();
            }
            else ShowChats();
            companion.Save();
            MarkChatButton();
        }

        void ShowChats()
        {
            companion.prefs.Hidden = false;
            PositionCompanion();
            companion.Show();
            companion.Clamp();
            PositionCompanion();
            if (demo) return;
            if (companion.feed == null)
                companion.feed = new ChatFeed(Dispatcher, companion.UseSidebar, companion.AfterActivation);
            else companion.feed.Pause(false);
        }

        // Both shells have 12 DIP of transparent shadow. Overlap the two shadow
        // margins, never the content. Change sides when the available area changes.
        void PositionCompanion()
        {
            if (isChat) { if (prefs.Docked) primary.PositionCompanion(); return; }
            if (companion == null || closing || placing || !IsLoaded || !companion.prefs.Docked) return;
            var h = new WindowInteropHelper(this).Handle;
            var source = HwndSource.FromHwnd(h);
            if (source == null || source.CompositionTarget == null) return;
            var tr = source.CompositionTarget.TransformFromDevice;
            var area = Screen.FromHandle(h).WorkingArea;
            var a = tr.Transform(new Point(area.Left,area.Top));
            var b = tr.Transform(new Point(area.Right,area.Bottom));
            double stepX = companion.Width - 14;
            double height = companion.ActualHeight > 0 ? companion.ActualHeight : 334;
            double x = Left - stepX, y = Top;
            if (x < a.X)
            {
                if (Left + Width + stepX <= b.X) x = Left + stepX;
                else if (Top + ActualHeight + height - 14 <= b.Y || Top - height + 14 >= a.Y)
                {
                    x = Left;
                    y = Top + ActualHeight + height - 14 <= b.Y ? Top + ActualHeight - 14 : Top - height + 14;
                }
                else x = Left - a.X >= b.X - Left - Width ? a.X : b.X - companion.Width;
            }
            placing = true;
            try
            {
                companion.Left = Math.Max(a.X,Math.Min(x,b.X - companion.Width));
                companion.Top = Math.Max(a.Y,Math.Min(y,b.Y - height));
            }
            finally { placing = false; }
        }

        void InitMockChats()
        {
            synced = true;
            sidebarRows = new List<SidebarRow>();
            string[] titles = { "周末露营清单和路线", "个人网站首页的排版", "日程安排与跨天冲突",
                "春日读书会邀请函", "给旅行照片挑一张封面", "露营装备和预算", "书店海报文案", "字幕里的译名统一" };
            for (int i = 0; i < titles.Length; i++)
                sidebarRows.Add(new SidebarRow { Key = "demo-" + i, Title = titles[i], Current = i == 1 });
        }

        void UseSidebar(List<SidebarRow> recent)
        {
            if (closing || !IsVisible) return;
            bool wasLive = sidebarRows != null;
            sidebarRows = recent != null && recent.Count > 0 ? recent : null;
            if (sidebarRows != null)
            {
                synced = true;
                stale = false;
                localRows.Clear();
                if (sidebarRows.Any(x => x.Current)) lastOpened = null;
            }
            else if (wasLive || !synced)
            {
                synced = false;
                primary.Poll();
            }
            RenderChats();
        }

        void UseLocal(List<Entry> recent)
        {
            synced = true;
            stale = recent == null;
            if (!stale) localRows = recent;
            RenderChats();
        }

        void InitSearch()
        {
            searchHost = new Border { CornerRadius = new CornerRadius(9), Margin = new Thickness(9,0,9,5),
                Padding = new Thickness(9,5,8,5), Visibility = Visibility.Collapsed };
            query = new TextBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                MaxLength = 160, FontSize = 13, Margin = new Thickness(6,0,2,0),
                VerticalContentAlignment = VerticalAlignment.Center, MinHeight = 23 };
            AutomationProperties.SetName(query,"搜索聊天标题");
            AutomationProperties.SetAutomationId(query,"ChatSearch");
            var container = new Grid();
            container.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            container.ColumnDefinitions.Add(new ColumnDefinition());
            Place(container,Symbol(Magnify,"#70849F",16),0);
            var placeholder = new TextBlock { Text = "搜索聊天标题", Foreground = ColorOf("#8190A5"),
                FontSize = 13, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(9,0,2,0) };
            Place(container,placeholder,1);
            Place(container,query,1);
            searchHost.Child = container;
            host.Children.Add(searchHost);
            query.TextChanged += delegate {
                placeholder.Visibility = query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                viewer.ScrollToTop(); RenderChats();
            };
            PreviewKeyDown += (s,e) =>
            {
                if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    if (!searching || prefs.Folded) ToggleSearch();
                    query.Focus(); query.SelectAll(); e.Handled = true;
                }
                else if (e.Key == Key.Escape && searching) { ToggleSearch(); e.Handled = true; }
                else if (e.Key == Key.Enter && query.IsKeyboardFocusWithin && displayed.Count > 0)
                { SelectChat(displayed[0]); e.Handled = true; }
                else if (e.Key == Key.Down && query.IsKeyboardFocusWithin && list.Children.Count > 0)
                { list.Children[0].Focus(); e.Handled = true; }
            };
        }

        void ResetSearchStyle()
        {
            searchHost.Background = ColorOf(hover);
            query.Foreground = ColorOf(ink); query.CaretBrush = ColorOf(ink);
            searchButton.Background = searching ? ColorOf(soft) : Brushes.Transparent;
            searchButton.Content = Symbol(Magnify,searching ? accent : muted,17);
            searchButton.ToolTip = searching ? "清空并收起搜索 (Esc)" : "搜索聊天 (Ctrl+F)";
            AutomationProperties.SetName(searchButton,(string)searchButton.ToolTip);
        }

        void ToggleSearch()
        {
            bool wasFolded = prefs.Folded;
            if (wasFolded && IsVisible) ToggleFold();
            searching = !searching || (wasFolded && IsVisible);
            if (!searching) query.Clear();
            ResetSearchStyle();
            UpdateButtons();
            if (searching) { Activate(); query.Focus(); query.SelectAll(); }
            else if (IsVisible) searchButton.Focus();
            Dispatcher.BeginInvoke(new Action(Clamp),DispatcherPriority.Loaded);
        }

        void SelectChat(Choice row)
        {
            if (demo) { Notice("这是演示数据，未打开对话。"); return; }
            if (row.Sidebar != null)
            {
                if (feed == null || !feed.Open(row.Sidebar)) Notice("正在切换，请稍候。");
                else pendingKey = row.Key;
                return;
            }
            if (row.Local == null) return;
            try
            {
                Jump.Open(row.Local.Id);
                lastOpened = row.Key;
                RenderChats();
            }
            catch (Exception) { Notice("无法跳转，请检查 Codex 链接的默认应用。"); }
        }

        void AfterActivation(bool opened)
        {
            if (!opened) Notice("聊天列表已变化，请在刷新后重新选择。");
            else
            {
                warning.Visibility = Visibility.Collapsed;
                lastOpened = pendingKey;
                RenderChats();
            }
            pendingKey = null;
        }

        static string TimeText(DateTime t)
        {
            if (t == DateTime.MinValue) return "";
            var local = t.ToLocalTime();
            return local.ToString(local.Date == DateTime.Today ? "HH:mm" :
                (local.Year == DateTime.Today.Year ? "MM/dd" : "yy/MM/dd"));
        }

        IEnumerable<Choice> Choices()
        {
            if (sidebarRows == null)
            {
                foreach (var item in localRows)
                {
                    var key = "local-" + item.Id;
                    yield return new Choice {
                        Key = key, Title = OneLine(item.Title,"未命名对话"),
                        Detail = OneLine(item.Project,"本机") + " · " + TimeText(item.UpdatedUtc),
                        Selected = key == lastOpened, Local = item
                    };
                }
                yield break;
            }
            currentKnown = sidebarRows.Any(x => x.Current);
            var titles = sidebarRows.Select(x => OneLine(x.Title,"未命名对话")).ToList();
            var totals = titles.GroupBy(t => t).ToDictionary(g => g.Key,g => g.Count());
            var ordinals = new Dictionary<string,int>();
            for (int i = 0; i < sidebarRows.Count; i++)
            {
                var item = sidebarRows[i];
                string title = titles[i];
                int n;
                ordinals.TryGetValue(title,out n);
                ordinals[title] = ++n;
                string duplicate = totals[title] > 1 ? n + "/" + totals[title] : "";
                yield return new Choice { Key = "recent-" + item.Key, Title = title,
                    Detail = duplicate, Selected = item.Current || (!currentKnown && lastOpened == "recent-" + item.Key), Sidebar = item };
            }
        }

        Button ChatItem(Choice item, int index)
        {
            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(prefs.Compact ? 22 : 26) });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = Symbol(Bubble, item.Selected ? accent : muted, 17);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            Place(body,icon,0);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,5,0) };
            var title = Label(item.Title,item.Selected ? accent : ink,13.5,item.Selected);
            names.Children.Add(title);
            if (item.Local != null) names.Children.Add(Label(item.Detail,muted,11.5,false));
            Place(body,names,1);
            var trailing = Inline();
            if (item.Sidebar != null && item.Detail.Length > 0)
            {
                var ordinal = Label(item.Detail, muted,11.5,false);
                ordinal.Margin = new Thickness(0,0,6,0);
                trailing.Children.Add(ordinal);
            }
            if (item.Selected)
                trailing.Children.Add(Label(item.Sidebar == null || !currentKnown ? "刚打开" : "当前",accent,11.5,true));
            else trailing.Children.Add(Symbol(Arrow, muted, 14));
            Place(body,trailing,2);
            string hint = item.Title + (item.Detail.Length == 0 ? "" :
                "\n" + (item.Sidebar == null ? item.Detail : "同名聊天 · 按侧栏顺序 " + item.Detail));
            var btn = ActionButton("Chat"+index,hint,body,Double.NaN,delegate { SelectChat(item); });
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.Height = 48;
            btn.Padding = prefs.Compact ? new Thickness(7,2,5,2) : new Thickness(10,2,10,2);
            btn.Margin = new Thickness(0,1,0,1);
            if (item.Selected) { btn.Background = ColorOf(soft); btn.Tag = ColorOf(soft); }
            var tip = Label(hint,ink,13,false);
            tip.MaxWidth = 345; tip.TextWrapping = TextWrapping.Wrap;
            btn.ToolTip = new ToolTip { Content = tip, Background = ColorOf(paper), BorderBrush = ColorOf(line) };
            ToolTipService.SetInitialShowDelay(btn,500);
            return btn;
        }

        void RenderChats()
        {
            var term = query.Text.Trim();
            var matches = Choices().Where(r => term.Length == 0 ||
                r.Title.IndexOf(term,StringComparison.OrdinalIgnoreCase) >= 0 ||
                (r.Local != null && r.Local.Project != null &&
                r.Local.Project.IndexOf(term,StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            count.Text = stale ? "待刷新" : !synced ? "…" :
                term.Length > 0 ? matches.Count + " 条" :
                demo ? "演示" : sidebarRows == null ? "本机 " + matches.Count : matches.Count.ToString();
            count.Foreground = ColorOf(stale ? muted : accent);
            count.ToolTip = sidebarRows == null ? "侧栏暂不可用，按本机记录显示" : "按桌面应用的最近列表排列";
            viewer.MaxHeight = searching ? 209 : 252;
            string signature = stale + "/" + synced + "/" + term + "/" +
                string.Join("\u0001", matches.Select(r => r.Key + "\0" + r.Title + "\0" + r.Detail + "\0" + r.Selected));
            if (signature == viewKey) return;
            if (Mouse.LeftButton == MouseButtonState.Pressed && list.IsMouseOver) return;
            string focused = null;
            for (int n = 0; n < list.Children.Count && n < displayed.Count; n++)
                if (list.Children[n].IsKeyboardFocusWithin) focused = displayed[n].Key;
            displayed = matches;
            viewKey = signature;
            list.Children.Clear();
            Button restore = null;
            for (int n = 0; n < displayed.Count; n++)
            {
                var btn = ChatItem(displayed[n], n);
                list.Children.Add(btn);
                if (displayed[n].Key == focused) restore = btn;
            }
            if (displayed.Count == 0)
            {
                var text = Label(!synced ? "正在读取最近聊天…" : stale ? "暂时读不到聊天，正在重试" :
                    term.Length > 0 ? "没有匹配的聊天" : "还没有最近聊天",muted,13,false);
                text.Margin = new Thickness(12,14,10,18);
                list.Children.Add(text);
            }
            if (restore != null) restore.Focus();
            Dispatcher.BeginInvoke(new Action(Clamp),DispatcherPriority.Loaded);
        }
    }
}
