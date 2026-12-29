// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace ThreadGlance
{
    public class SidebarRow
    {
        public string Key, Title;
        public bool Current;
    }

    // Construct and call this on one MTA thread. A snapshot contains no COM
    // references. Re-resolve the whole scope before invoking a specific button.
    public class SidebarReader
    {
        const string AppId = "OpenAI.Codex_2p2nqsd0c76g0!App";
        const int Children = 2, Descendants = 4;
        const int Runtime = 30000, Bounds = 30001, TypeId = 30003, Name = 30005,
            Enabled = 30010, Offscreen = 30022, CanInvoke = 30031,
            Role = 30101, Aria = 30102, InvokePattern = 10000;
        const int Button = 50000, ListControl = 50008, Text = 50020, Group = 50026,
            Document = 50030, Pane = 50033;
        IAutomation uia;
        ICondition all, lists, buttons;
        ICache structure, rows, status;
        Dictionary<string, string> published;
        List<SidebarRow> last;
        IntPtr lastWindow;
        int lastPid;

        public List<SidebarRow> Read()
        {
            try
            {
                // A minimized Chromium window may expose an empty accessibility
                // tree. Retain its last known list without touching the window.
                if (published != null && IsTarget(lastWindow, lastPid) && IsIconic(lastWindow))
                    return Copy(last);
                published = null;
                last = null;
                Snapshot view = Scan();
                if (view == null || view.Rows.Count == 0) return null;
                var original = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (SidebarRow row in view.Rows) original.Add(row.Key, row.Title);
                last = Copy(view.Rows);
                lastWindow = view.Window;
                lastPid = view.Pid;
                published = original;
                return view.Rows;
            }
            catch (Exception) { published = null; last = null; return null; }
        }

        static List<SidebarRow> Copy(List<SidebarRow> source)
        {
            // Cached rows deliberately omit "current" until we see it live.
            return source.ConvertAll(r => new SidebarRow { Key = r.Key, Title = r.Title });
        }

        public bool Activate(SidebarRow row)
        {
            try
            {
                string title;
                if (row == null || row.Key == null || published == null ||
                    !published.TryGetValue(row.Key, out title) || row.Title != title) return false;
                if (!IsTarget(lastWindow, lastPid)) return false;
                if (IsIconic(lastWindow))
                {
                    // Only an explicit click restores the previously read window.
                    if (!ShowWindowAsync(lastWindow, 9 /* SW_RESTORE */)) return false;
                    for (int i = 0; i < 24 && IsIconic(lastWindow); i++)
                        System.Threading.Thread.Sleep(40);
                }
                IInvoke action = Resolve(row);
                if (action == null) return false;
                action.Invoke();
                if (IsTarget(lastWindow, lastPid)) SetForegroundWindow(lastWindow);
                return true;
            }
            catch (Exception) { return false; }
        }

        IInvoke Resolve(SidebarRow row)
        {
            Snapshot view = Scan(false);
            if (view == null || view.Window != lastWindow || view.Pid != lastPid) return null;
            int index = Match(view.Rows, row);
            if (index < 0) return null;
            IElement button = view.Elements[index];
            IInvoke action = button.GetCurrentPattern(InvokePattern) as IInvoke;
            if (action == null || !object.Equals(button.Current(Enabled), true) ||
                !IsTarget(view.Window, view.Pid) || IsIconic(view.Window)) return null;

            // A recycled row or changed name invalidates the click. Never fall
            // back to its old index, a title-only match, or a nearby menu.
            string now = button.Current(Name) as string;
            if (now != row.Title || Key(view.Scope, button.GetRuntimeId(), now) != row.Key)
                return null;
            return action;
        }

        internal bool CanResolve(SidebarRow row) { return Resolve(row) != null; }

        internal static int Match(List<SidebarRow> live, SidebarRow wanted)
        {
            if (wanted == null || string.IsNullOrEmpty(wanted.Key) ||
                string.IsNullOrWhiteSpace(wanted.Title)) return -1;
            int found = -1;
            for (int i = 0; i < live.Count; i++)
            {
                if (live[i].Key != wanted.Key) continue;
                if (found >= 0 || live[i].Title != wanted.Title) return -1;
                found = i;
            }
            return found;
        }

        static string Id(int[] parts)
        {
            if (parts == null || parts.Length == 0) throw new InvalidOperationException();
            return string.Join(".", Array.ConvertAll(parts,
                n => n.ToString(CultureInfo.InvariantCulture)));
        }

        internal static string Key(string scope, int[] runtime, string title)
        {
            return scope + "|" + Id(runtime) + "|" + title;
        }

        internal static bool Selected(string attributes)
        {
            if (!string.IsNullOrEmpty(attributes))
                foreach (string attribute in attributes.Split(';'))
                    if (attribute == "current=page" || attribute == "current=true") return true;
            return false;
        }

        sealed class Snapshot
        {
            public IntPtr Window;
            public int Pid;
            public string Scope;
            public readonly List<SidebarRow> Rows = new List<SidebarRow>();
            public readonly List<IElement> Elements = new List<IElement>();
        }

        Snapshot Scan(bool markCurrent = true)
        {
            var view = new Snapshot();
            foreach (Process process in Process.GetProcessesByName("ChatGPT"))
            {
                using (process)
                {
                    IntPtr handle = process.MainWindowHandle;
                    if (!IsTarget(handle, process.Id) || IsIconic(handle)) continue;
                    if (view.Window != IntPtr.Zero) return null;
                    view.Window = handle;
                    view.Pid = process.Id;
                }
            }
            if (view.Window == IntPtr.Zero) return null;
            if (uia == null) Initialize();
            IElement window = uia.ElementFromHandle(view.Window);
            int remaining = 24;
            IElement sidebar = Sidebar(window, 0, 0, ref remaining);
            if (sidebar == null) return null;
            IElement nav = Navigation(sidebar, 0);
            if (nav == null) return null;
            IElement projects;
            IElement list = RecentList(nav, out projects);
            if (list == null) return null;
            double[] area = list.Cached(Bounds) as double[];
            if (area == null || area[2] < 100 || area[3] <= 0) return null;
            view.Scope = view.Pid + ":" + view.Window.ToInt64() + ":" +
                Id((int[])nav.Cached(Runtime)) + ":" + Id((int[])list.Cached(Runtime));
            IElements candidates = list.FindAllBuildCache(Descendants, buttons, rows);
            int count = candidates.Count();
            if (count > 2000) return null;
            for (int i = 0; i < count; i++)
            {
                IElement button = candidates.At(i);
                // A scrolled-out row can still be invoked. Archive and options
                // buttons are narrow trailing siblings inside the same list item.
                if (!MainButton(area, button.Cached(Bounds) as double[]) ||
                    !object.Equals(button.Cached(CanInvoke), true)) continue;
                string title = button.Cached(Name) as string;
                if (string.IsNullOrWhiteSpace(title)) continue;
                view.Rows.Add(new SidebarRow {
                    Title = title,
                    Key = Key(view.Scope, (int[])button.Cached(Runtime), title),
                    Current = Selected(button.Cached(Aria) as string)
                });
                view.Elements.Add(button);
            }
            if (markCurrent && projects != null && !view.Rows.Exists(r => r.Current))
            {
                try { MarkCurrent(view.Rows, CurrentProjectTitle(projects)); }
                catch (COMException) { } // May have collapsed during the scan.
            }
            return IsTarget(view.Window, view.Pid) && !IsIconic(view.Window) ? view : null;
        }

        // Codex may mark a project copy instead of its copy under Recents.
        // A unique, case-sensitive match is useful ONLY as a display hint.
        internal static void MarkCurrent(List<SidebarRow> recent, string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return;
            SidebarRow match = null;
            foreach (SidebarRow row in recent)
            {
                if (row.Current) return;
                if (row.Title != title) continue;
                if (match != null) return;
                match = row;
            }
            if (match != null) match.Current = true;
        }

        string CurrentProjectTitle(IElement projects)
        {
            double[] area = projects.Cached(Bounds) as double[];
            if (area == null || area[2] < 100) return null;
            IElements items = projects.FindAllBuildCache(Descendants, buttons, status);
            int count = items.Count();
            if (count > 2000) return null;
            IElement selected = null;
            for (int i = 0; i < count; i++)
            {
                IElement item = items.At(i);
                if (!Selected(item.Cached(Aria) as string) ||
                    !MainButton(area, item.Cached(Bounds) as double[])) continue;
                if (selected != null) return null;
                selected = item;
            }
            return selected == null ? null : selected.Current(Name) as string;
        }

        internal static bool MainButton(double[] area, double[] rect)
        {
            return rect != null && rect.Length == 4 && rect[3] >= 15 &&
                Math.Abs(rect[0] - area[0]) <= area[2] * .05 &&
                rect[2] >= area[2] * .75 && rect[2] <= area[2] * 1.05;
        }

        void Initialize()
        {
            var api = (IAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(
                new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E")));
            all = api.CreateTrueCondition();
            buttons = api.CreatePropertyCondition(TypeId, Button);
            lists = api.CreatePropertyCondition(TypeId, ListControl);
            structure = api.CreateCacheRequest();
            rows = api.CreateCacheRequest();
            status = api.CreateCacheRequest();
            status.AddProperty(Aria);
            status.AddProperty(Bounds);
            foreach (int id in new int[] { TypeId, Bounds, Runtime, Role, Offscreen })
            {
                structure.AddProperty(id);
                rows.AddProperty(id);
            }
            foreach (int id in new int[] { Name, Aria, CanInvoke }) rows.AddProperty(id);
            uia = api;
        }

        // Walk only the application frame and the first document wrappers.
        // Request no names or text until inside the complementary region.
        IElement Sidebar(IElement parent, int depth, int documentDepth, ref int remaining)
        {
            if (depth > 15 || documentDepth > 3 || --remaining < 0) return null;
            IElements children = parent.FindAllBuildCache(Children, all, structure);
            int count = children.Count();
            if (count > 24) return null;
            for (int i = 0; i < count; i++)
            {
                IElement child = children.At(i);
                int type = (int)child.Cached(TypeId);
                if (type != Group && type != Pane && type != Document) continue;
                if (object.Equals(child.Cached(Offscreen), true)) continue;
                string role = child.Cached(Role) as string;
                if (role == "complementary") return child;
                if (role == "main" || role == "article" || role == "log") continue;
                int level = type == Document ? 1 : documentDepth > 0 ? documentDepth + 1 : 0;
                IElement match = Sidebar(child, depth + 1, level, ref remaining);
                if (match != null) return match;
            }
            return null;
        }

        IElement Navigation(IElement region, int depth)
        {
            if (depth > 2) return null;
            IElements children = region.FindAllBuildCache(Children, all, structure);
            int count = children.Count();
            if (count > 12) return null;
            for (int i = 0; i < count; i++)
            {
                IElement child = children.At(i);
                if ((int)child.Cached(TypeId) != Group ||
                    object.Equals(child.Cached(Offscreen), true)) continue;
                if (child.Cached(Role) as string == "navigation")
                {
                    string name = child.Current(Name) as string;
                    if (name == "聊天历史记录" || name == "Chat history" || name == "Chat History")
                        return child;
                    continue;
                }
                IElement match = Navigation(child, depth + 1);
                if (match != null) return match;
            }
            return null;
        }

        IElement RecentList(IElement nav, out IElement projects)
        {
            projects = null;
            IElements children = nav.FindAllBuildCache(Children, all, rows);
            int count = children.Count();
            bool recent = false, project = false;
            for (int i = 0; i < count; i++)
            {
                IElement child = children.At(i);
                int type = (int)child.Cached(TypeId);
                if (type == Text)
                {
                    string name = child.Cached(Name) as string;
                    recent = name == "最近" || name == "Recent" || name == "Recents";
                    project = name == "项目" || name == "Projects";
                }
                else if (project && type == Group) { projects = child; project = false; }
                else if (recent && type == Group)
                {
                    IElements found = child.FindAllBuildCache(Descendants, lists, structure);
                    return found.Count() == 1 ? found.At(0) : null;
                }
            }
            return null;
        }

        static bool IsTarget(IntPtr window, int expectedPid)
        {
            int pid;
            if (window == IntPtr.Zero || !IsWindowVisible(window) ||
                GetWindowThreadProcessId(window, out pid) == 0 || pid != expectedPid) return false;
            IntPtr process = OpenProcess(0x1000, false, pid);
            if (process == IntPtr.Zero) return false;
            try
            {
                int length = 256;
                var id = new StringBuilder(length);
                return GetApplicationUserModelId(process, ref length, id) == 0 &&
                    id.ToString() == AppId;
            }
            finally { CloseHandle(process); }
        }

        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int command);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr process);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int GetApplicationUserModelId(IntPtr process, ref int length, StringBuilder id);

        // UIAutomationClient.h, IUnknown ABI. The Framework 4.8 managed UIA
        // wrappers omit AriaRole/AriaProperties. Keep only the slots used here.
        [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAutomation
        {
            void Skip00(); void Skip01(); void Skip02();
            IElement ElementFromHandle(IntPtr window);
            void Skip04(); void Skip05(); void Skip06(); void Skip07();
            void Skip08(); void Skip09(); void Skip10(); void Skip11();
            void Skip12(); void Skip13(); void Skip14(); void Skip15(); void Skip16();
            ICache CreateCacheRequest();
            ICondition CreateTrueCondition();
            void Skip19();
            ICondition CreatePropertyCondition(int id, [MarshalAs(UnmanagedType.Struct)] object value);
        }

        [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IElement
        {
            void Skip00();
            [return: MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_I4)]
            int[] GetRuntimeId();
            void Skip02(); void Skip03(); void Skip04();
            IElements FindAllBuildCache(int scope, ICondition condition, ICache request);
            void Skip06();
            [return: MarshalAs(UnmanagedType.Struct)] object Current(int id);
            void Skip08();
            [return: MarshalAs(UnmanagedType.Struct)] object Cached(int id);
            void Skip10(); void Skip11(); void Skip12();
            [return: MarshalAs(UnmanagedType.IUnknown)] object GetCurrentPattern(int id);
        }

        [ComImport, Guid("14314595-B4BC-4055-95F2-58F2E42C9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IElements { int Count(); IElement At(int index); }

        [ComImport, Guid("B32A92B5-BC25-4078-9C08-D7EE95C48E03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICache { void AddProperty(int id); }

        [ComImport, Guid("352FFBA8-0973-437C-A61F-F64CAFD81DF9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICondition { }

        [ComImport, Guid("FB377FBE-8EA6-46D5-9C73-6499642D3059"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInvoke { void Invoke(); }
    }
}
