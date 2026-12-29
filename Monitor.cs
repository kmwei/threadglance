// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace ThreadGlance
{
    public class Entry
    {
        public string Id, Project, Title, State;
        public DateTime UpdatedUtc;
    }

    public class CodexMonitor
    {
        readonly string home, database;
        readonly Dictionary<string, Tail> cache = new Dictionary<string, Tail>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> labelIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> taskIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> recentIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long labelSize = -1, labelStamp;
        readonly Func<DateTime> now;

        public CodexMonitor() : this(ResolveHome(), Environment.GetEnvironmentVariable("CODEX_SQLITE_HOME"), () => DateTime.UtcNow) {}

        internal CodexMonitor(string root, string sqliteRoot, Func<DateTime> clock)
        {
            home = Local(root);
            database = Path.Combine(String.IsNullOrWhiteSpace(sqliteRoot) ? home : Local(sqliteRoot), "state_5.sqlite");
            now = clock;
        }

        static string ResolveHome()
        {
            string value = Environment.GetEnvironmentVariable("CODEX_HOME");
            return String.IsNullOrWhiteSpace(value)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex")
                : value;
        }

        static string Local(string path)
        {
            path = (path ?? "").Replace('/', '\\');
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path.Substring(4);
            if (path.Length < 3 || !Char.IsLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
                path.IndexOf(':', 2) >= 0 || new DriveInfo(path.Substring(0, 3)).DriveType == DriveType.Network)
                throw new IOException("数据目录必须位于本机磁盘。");
            return Path.GetFullPath(path);
        }

        static string ProjectName(string cwd)
        {
            string clean = cwd.Replace('/', '\\').TrimEnd('\\');
            int sep = clean.LastIndexOf('\\');
            string name = clean.Substring(sep + 1);
            return String.IsNullOrWhiteSpace(name) ? "本地" : name;
        }

        internal static bool ValidId(string id)
        {
            Guid value;
            return id != null && id.Length == 36 && Guid.TryParseExact(id, "D", out value) && value != Guid.Empty;
        }

        sealed class Record
        {
            public string Id, Cwd, Title, Path;
            public long Milliseconds;
        }

        public List<Entry> Read()
        {
            List<Record> records = ReadRecords(false);
            var items = new List<Entry>();
            DateTime clock = now();
            foreach (Record record in records)
            {
                var observation = ReadTail(record);
                items.Add(Describe(record, observation.State(clock), observation.LastUtc));
            }
            foreach (string id in cache.Keys.Where(k => !taskIds.Contains(k)).ToArray()) cache.Remove(id);
            return items.OrderBy(item => Priority(item.State)).ThenByDescending(item => item.UpdatedUtc)
                .ThenBy(item => item.Id, StringComparer.Ordinal).Take(24).ToList();
        }

        // A chat can be active in the task pane without being the most recent
        // conversation. Keep SQLite's chat order and never open its rollout here.
        public List<Entry> ReadRecent()
        {
            return ReadRecords(true).Select(r => Describe(r, "unknown", DateTime.MinValue)).ToList();
        }

        List<Record> ReadRecords(bool recent)
        {
            List<Record> records = ReadDatabase(recent);
            HashSet<string> ids = recent ? recentIds : taskIds;
            ids.Clear();
            records.RemoveAll(r => !ValidId(r.Id) || !ids.Add(r.Id));
            // The two result sets have different limits and may not overlap.
            // Keep their bounded union so alternating calls share one index.
            var wanted = new HashSet<string>(taskIds, StringComparer.OrdinalIgnoreCase);
            wanted.UnionWith(recentIds);
            LoadLabels(wanted);
            return records;
        }

        Entry Describe(Record record, string state, DateTime stamp)
        {
            string name;
            if (!labels.TryGetValue(record.Id, out name)) name = record.Title;
            if (String.IsNullOrWhiteSpace(name)) name = "未命名对话";
            if (stamp == DateTime.MinValue && record.Milliseconds > 0 && record.Milliseconds < 253402300799999L)
                stamp = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(record.Milliseconds);
            return new Entry {
                Id = record.Id, Title = name.Trim().Replace('\r', ' ').Replace('\n', ' '),
                Project = ProjectName(record.Cwd), State = state,
                UpdatedUtc = DateTime.SpecifyKind(stamp, DateTimeKind.Utc)
            };
        }

        static int Priority(string state)
        {
            if (state == "running") return 0;
            if (state == "waiting") return 1;
            if (state == "done" || state == "stopped") return 2;
            return 3;
        }

        sealed class Tail
        {
            public string Path, Signal;
            public long Length, Stamp;
            public DateTime LastUtc;

            public string State(DateTime clock)
            {
                if (Signal == null || LastUtc == DateTime.MinValue || LastUtc > clock.AddMinutes(5)) return "unknown";
                TimeSpan age = clock - LastUtc;
                if (Signal == "running" && age > TimeSpan.FromMinutes(15)) return "unknown";
                if (Signal == "waiting" && age > TimeSpan.FromHours(12)) return "unknown";
                if ((Signal == "done" || Signal == "stopped") && age > TimeSpan.FromMinutes(10)) return "idle";
                return Signal;
            }
        }

        Tail ReadTail(Record record)
        {
            try
            {
                string path = Local(record.Path);
                if (!path.StartsWith(Path.Combine(home, "sessions") + "\\", StringComparison.OrdinalIgnoreCase) ||
                    !path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ||
                    !PlainPath(home, path)) return new Tail();
                FileInfo info = new FileInfo(path);
                if (!info.Exists) return new Tail();
                Tail prior;
                if (cache.TryGetValue(record.Id, out prior) && prior.Path == path &&
                    prior.Stamp == info.LastWriteTimeUtc.Ticks && prior.Length == info.Length) return prior;
                bool append = prior != null && prior.Path == path && prior.Length < info.Length;
                var result = new Tail { Path = path, Length = info.Length, Stamp = info.LastWriteTimeUtc.Ticks };
                using (var file = Open(path))
                {
                    // Search backwards for a structural lifecycle marker. A new
                    // block can contain many large non-status events between polls.
                    long lower = Math.Max(0, info.Length - 8 * 1024 * 1024);
                    long end = info.Length;
                    int block = 65536;
                    while (end > lower && result.Signal == null)
                    {
                        long start = Math.Max(lower, end - block);
                        byte[] bytes = Chunk(file, start, end);
                        int first = start == 0 ? 0 : Array.IndexOf(bytes, (byte)10) + 1;
                        if (first > 0 || start == 0)
                        {
                            for (int hi = bytes.Length; hi > first && result.Signal == null;)
                            {
                                if (bytes[hi - 1] == 10) hi--;
                                if (hi <= first) break;
                                int lo = Array.LastIndexOf(bytes, (byte)10, hi - 1, hi - first) + 1;
                                if (lo < first) lo = first;
                                Observe(bytes, lo, hi, result);
                                hi = lo;
                            }
                            if (append && start + first <= prior.Length)
                            {
                                if (result.Signal == null) result.Signal = prior.Signal;
                                if (result.LastUtc == DateTime.MinValue) result.LastUtc = prior.LastUtc;
                                break;
                            }
                            end = start + first;
                        }
                        if (start == lower) break;
                        block = Math.Min(8 * 1024 * 1024, block * 4);
                    }
                }
                cache[record.Id] = result;
                return result;
            }
            catch (Exception e) { if (!FileFailure(e)) throw; return new Tail(); }
        }

        static bool FileFailure(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
                e is NotSupportedException || e is System.Security.SecurityException;
        }

        // Never follow a junction or a symlink supplied by a stored rollout path.
        // Start under the explicitly configured directory and check each component
        // before descending into it, including the file at the end.
        static bool PlainPath(string root, string path)
        {
            int from = root.TrimEnd('\\').Length + 1;
            while (from < path.Length)
            {
                int end = path.IndexOf('\\', from);
                string part = end < 0 ? path : path.Substring(0, end);
                if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0) return false;
                if (end < 0) return true;
                from = end + 1;
            }
            return false;
        }

        static FileStream Open(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }

        static byte[] Chunk(FileStream file, long start, long end)
        {
            byte[] bytes = new byte[checked((int)(end - start))];
            file.Position = start;
            int done = 0;
            while (done < bytes.Length)
            {
                int n = file.Read(bytes, done, bytes.Length - done);
                if (n == 0) throw new EndOfStreamException();
                done += n;
            }
            return bytes;
        }

        static void Observe(byte[] bytes, int lo, int hi, Tail result)
        {
            while (hi > lo && bytes[hi - 1] <= 32) hi--;
            if (hi <= lo || bytes[hi - 1] != '}') return;
            var item = new Fields(bytes, lo, hi);
            DateTime time;
            if (!DateTime.TryParse(item.Text("timestamp", 52), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out time)) return;
            if (result.LastUtc == DateTime.MinValue) result.LastUtc = time;
            string type = item.Text("type", 40);
            if (type == "turn_context") { result.Signal = "running"; return; }
            if (type != "event_msg" && type != "response_item") return;
            Fields payload = item.Child("payload");
            string kind = payload.Text("type", 60);
            if (type == "event_msg")
            {
                switch (kind)
                {
                    case "task_started": case "turn_started": case "user_input_received":
                    case "approval_response": result.Signal = "running"; break;
                    case "task_complete": case "turn_completed": case "task_completed": result.Signal = "done"; break;
                    case "turn_aborted": case "task_aborted": case "turn_failed": result.Signal = "stopped"; break;
                    case "request_user_input": case "user_input_requested": case "approval_request":
                    case "exec_approval_request": case "apply_patch_approval_request": result.Signal = "waiting"; break;
                    case "agent_message":
                        if (Final(payload)) result.Signal = "done";
                        break;
                }
            }
            else if (kind == "message" && payload.Text("role", 24) == "assistant" && Final(payload))
                result.Signal = "done";
            else if (kind == "function_call")
                result.Signal = payload.Text("name", 80) == "request_user_input" ? "waiting" : "running";
            else if (kind == "function_call_output") result.Signal = "running";
        }

        static bool Final(Fields payload)
        {
            string phase = payload.Text("phase", 24);
            return phase == "final_answer" || phase == "final";
        }

        void LoadLabels(HashSet<string> ids)
        {
            try
            {
                string path = Path.Combine(home, "session_index.jsonl");
                var info = new FileInfo(path);
                if (!info.Exists || !PlainPath(home, path)) { labels.Clear(); labelSize = -1; return; }
                if (labelSize == info.Length && labelStamp == info.LastWriteTimeUtc.Ticks && labelIds.SetEquals(ids)) return;
                long start = Math.Max(0, info.Length - 4 * 1024 * 1024);
                byte[] bytes;
                using (var file = Open(path)) bytes = Chunk(file, start, info.Length);
                var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var stamps = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
                int lo = start == 0 ? 0 : Array.IndexOf(bytes, (byte)10) + 1;
                for (int i = lo; i <= bytes.Length; i++)
                {
                    if (i < bytes.Length && bytes[i] != 10) continue;
                    int hi = i;
                    while (hi > lo && bytes[hi - 1] <= 32) hi--;
                    if (hi > lo && bytes[hi - 1] == '}')
                    {
                        var fields = new Fields(bytes, lo, hi);
                        string id = fields.Text("id", 36);
                        if (ids.Contains(id))
                        {
                            string name = fields.Text("thread_name", 4096);
                            DateTime date, previous;
                            bool timed = DateTime.TryParse(fields.Text("updated_at", 52), CultureInfo.InvariantCulture,
                                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out date);
                            if (!String.IsNullOrWhiteSpace(name) && (!timed || !stamps.TryGetValue(id, out previous) || previous <= date))
                            {
                                names[id] = name;
                                stamps[id] = date;
                            }
                        }
                    }
                    lo = i + 1;
                }
                labels = names;
                labelIds = ids;
                labelSize = info.Length;
                labelStamp = info.LastWriteTimeUtc.Ticks;
            }
            catch (Exception e) { if (!FileFailure(e)) throw; }
        }

        // Byte-level field reader. Skip strings and nested values without
        // turning message bodies, commands or tool outputs into .NET strings.
        struct Fields
        {
            readonly byte[] data;
            readonly int start, end;
            public Fields(byte[] bytes, int lo, int hi) { data = bytes; start = lo; end = hi; }
            int Space(int i) { while (i < end && data[i] <= 32) i++; return i; }
            int AfterString(int i)
            {
                for (i++; i < end; i++)
                {
                    if (data[i] == '"') return i + 1;
                    if (data[i] == '\\') i++;
                }
                return end;
            }
            int Skip(int at)
            {
                int depth = 0;
                while (at < end)
                {
                    byte c = data[at];
                    if (c == '"') { at = AfterString(at); continue; }
                    if (depth == 0 && (c == ',' || c == '}' || c == ']')) break;
                    if (c == '{' || c == '[') depth++;
                    if (c == '}' || c == ']') depth--;
                    at++;
                }
                return at;
            }
            int Find(string key)
            {
                int at = Space(start);
                if (at >= end || data[at++] != '{') return end;
                while ((at = Space(at)) < end && data[at] == '"')
                {
                    int finish = AfterString(at);
                    bool match = finish - at == key.Length + 2;
                    for (int j = 0; match && j < key.Length; j++) match = data[at + 1 + j] == key[j];
                    at = Space(finish);
                    if (at >= end || data[at] != ':') return end;
                    at = Space(at + 1);
                    if (match) return at;
                    at = Skip(at);
                    if (at >= end || data[at++] != ',') break;
                }
                return end;
            }
            public Fields Child(string key) { return new Fields(data, Find(key), end); }
            public string Text(string key, int maxBytes)
            {
                int at = Find(key);
                if (at >= end || data[at] != '"') return null;
                int stop = AfterString(at) - 1;
                if (stop <= at || data[stop] != '"' || stop - at - 1 > maxBytes) return null;
                string text = Encoding.UTF8.GetString(data, at + 1, stop - at - 1);
                if (text.IndexOf('\\') < 0) return text;
                var decoded = new StringBuilder();
                for (int i = 0; i < text.Length; i++)
                {
                    if (text[i] != '\\') { decoded.Append(text[i]); continue; }
                    if (++i >= text.Length) return null;
                    if (text[i] == 'u')
                    {
                        int code;
                        if (i + 4 >= text.Length || !Int32.TryParse(text.Substring(i + 1, 4),
                            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) return null;
                        decoded.Append((char)code);
                        i += 4;
                    }
                    else decoded.Append("nrtfb".IndexOf(text[i]) >= 0 ? ' ' : text[i]);
                }
                return decoded.ToString();
            }
        }

        List<Record> ReadDatabase(bool recent)
        {
            if (!File.Exists(database)) throw new IOException("未找到 Codex 本地任务数据库。");
            if (!PlainPath(Path.GetDirectoryName(database), database)) throw new IOException("请使用本地 Codex 数据库。");
            IntPtr db;
            int rc = Sql.sqlite3_open_v2(Sql.Bytes(database), out db, 1, IntPtr.Zero);
            try
            {
                if (rc != 0) throw new IOException("无法只读打开 Codex 数据库。");
                Sql.sqlite3_busy_timeout(db, 120);
                var fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Sql.Query(db, "PRAGMA table_info(threads)", s => fields.Add(Sql.Text(s, 1)));
                bool edges = false;
                Sql.Query(db, "PRAGMA table_info(thread_spawn_edges)", s => { if (Sql.Text(s, 1) == "child_thread_id") edges = true; });
                string title = fields.Contains("name") ? "coalesce(nullif(name,''),title)" : "title";
                string stamp = fields.Contains("updated_at") ? "updated_at*1000" : "0";
                if (fields.Contains("updated_at_ms"))
                    stamp = recent ? "coalesce(nullif(updated_at_ms,0)," + stamp + ")" : "coalesce(updated_at_ms," + stamp + ")";
                string sort = stamp;
                if (fields.Contains("recency_at_ms"))
                {
                    if (recent) stamp = sort = "coalesce(nullif(recency_at_ms,0)," + stamp + ")";
                    else sort = "max(coalesce(recency_at_ms,0)," + stamp + ")";
                }
                string rollout = recent ? "NULL" : "rollout_path";
                string query = "SELECT id,cwd,substr(" + title + ",1,512)," + rollout + "," + stamp +
                    " FROM threads AS t WHERE archived=0 AND length(id)=36";
                if (fields.Contains("source"))
                    query += " AND lower(source) IN ('cli','vscode','desktop','codex','appserver','app_server','app-server','codex_app',"
                        + "'{\"custom\":\"atlas\"}','{\"custom\":\"chatgpt\"}')";
                if (fields.Contains("thread_source"))
                    query += " AND lower(coalesce(thread_source,'')) NOT IN ('agent','subagent','automation','background','guardian_review','system','system_task')";
                foreach (string col in new[] { "agent_role", "agent_path", "agent_nickname", "attached_thread_parent_id" })
                    if (fields.Contains(col)) query += " AND coalesce(" + col + ",'')=''";
                if (edges) query += " AND NOT EXISTS(SELECT 1 FROM thread_spawn_edges e WHERE e.child_thread_id=t.id)";
                if (recent)
                {
                    // Reject malformed keys before applying the 200-chat cap.
                    query += " AND substr(id,9,1)='-' AND substr(id,14,1)='-' AND substr(id,19,1)='-' AND substr(id,24,1)='-'"
                        + " AND length(replace(id,'-',''))=32 AND replace(id,'-','') NOT GLOB '*[^0-9A-Fa-f]*'"
                        + " AND id<>'00000000-0000-0000-0000-000000000000'";
                }
                query += " ORDER BY " + sort + (recent ? " DESC, id DESC LIMIT 200" : " DESC, id LIMIT 64");
                var output = new List<Record>();
                Sql.Query(db, query, s => output.Add(new Record { Id = Sql.Text(s, 0), Cwd = Sql.Text(s, 1),
                    Title = Sql.Text(s, 2), Path = Sql.Text(s, 3), Milliseconds = Sql.sqlite3_column_int64(s, 4) }));
                return output;
            }
            finally { if (db != IntPtr.Zero) Sql.sqlite3_close(db); }
        }

        internal static class Sql
        {
            const string Library = "winsqlite3.dll";
            [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] internal static extern int sqlite3_open_v2(byte[] name, out IntPtr db, int flags, IntPtr vfs);
            [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] internal static extern int sqlite3_close(IntPtr db);
            [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] internal static extern int sqlite3_busy_timeout(IntPtr db, int time);
            [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int len, out IntPtr stmt, IntPtr tail);
            [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
            [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
            [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text16(IntPtr stmt, int index);
            [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] internal static extern long sqlite3_column_int64(IntPtr stmt, int index);
            internal static byte[] Bytes(string value) { return Encoding.UTF8.GetBytes(value + "\0"); }
            internal static string Text(IntPtr stmt, int i) { return Marshal.PtrToStringUni(sqlite3_column_text16(stmt, i)) ?? ""; }
            internal static void Query(IntPtr db, string sql, Action<IntPtr> visit)
            {
                IntPtr statement;
                int rc = sqlite3_prepare_v2(db, Bytes(sql), -1, out statement, IntPtr.Zero);
                if (rc != 0) throw new IOException("无法读取任务结构，数据库可能正在使用或版本不匹配。");
                try
                {
                    while ((rc = sqlite3_step(statement)) == 100) visit(statement);
                    if (rc != 101) throw new IOException("读取任务列表时数据库暂不可用。");
                }
                finally { sqlite3_finalize(statement); }
            }
        }
    }
}
