// SPDX-License-Identifier: MIT
// Run from the project root. All synthetic fixtures live in an isolated .runs directory.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ThreadGlance;
using Sql = ThreadGlance.CodexMonitor.Sql;

internal static class MonitorTests
{
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
    static readonly DateTime Clock = new DateTime(2026, 8, 2, 0, 3, 0, DateTimeKind.Utc);
    static readonly string Root = Path.Combine(Environment.CurrentDirectory, ".runs", "monitor-" + Guid.NewGuid().ToString("N"));
    static readonly string Data = Path.Combine(Root, "数据");
    static readonly string Sessions = Path.Combine(Root, @"sessions\2026\08\01");
    static readonly string Database = Path.Combine(Data, "state_5.sqlite");
    static readonly string Index = Path.Combine(Root, "session_index.jsonl");
    static int checks;
    static DateTime now = Clock;
    static int Main()
    {
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Sessions);
        try
        {
            Fixture();
            MembershipAndState();
            Updates();
            LimitsAndFailures();
            RecentConversations();
            RecentLimitAndSharedIndex();
            RecentLegacyDatabase();
            Console.WriteLine("PASS: " + checks + " synthetic monitor assertions");
            return 0;
        }
        finally
        {
            // Delete only the named synthetic files created by this test.
            foreach (string f in Directory.GetFiles(Sessions, "rollout-*.jsonl")) File.Delete(f);
            File.Delete(Index);
            File.Delete(Database);
            File.Delete(Path.Combine(Root, "untrusted.jsonl"));
            foreach (string dir in new[] { Sessions, Path.GetDirectoryName(Sessions),
                Path.Combine(Root, "sessions", "2026"), Path.Combine(Root, "sessions"), Data, Root })
                if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
        }
    }

    static void Check(bool value, string description)
    {
        checks++;
        if (!value) throw new Exception("FAILED: " + description);
    }

    static string Id(int n) { return "01234567-0000-7000-8000-" + n.ToString("D12"); }
    static string Log(int n) { return Path.Combine(Sessions, "rollout-" + Id(n) + ".jsonl"); }
    static string Q(string text) { return "'" + text.Replace("'", "''") + "'"; }
    static CodexMonitor Create() { return new CodexMonitor(Root, Data, () => now); }
    static string Event(string kind, int secondsAgo)
    {
        return Row("event_msg", "{\"type\":\"" + kind + "\"}", secondsAgo);
    }
    static string Row(string type, string payload, int secondsAgo)
    {
        return "{\"timestamp\":\"" + Clock.AddSeconds(-secondsAgo).ToString("o", CultureInfo.InvariantCulture)
            + "\",\"version\":null,\"type\":\"" + type + "\",\"payload\":" + payload + "}\n";
    }
    static string Label(int n, string value)
    {
        return "{\"id\":\"" + Id(n) + "\",\"thread_name\":\"" + value + "\"}\n";
    }
    static void Execute(IntPtr db, string text) { Sql.Query(db, text, delegate(IntPtr stmt) {}); }

    static void Add(IntPtr db, int n, string source, string origin, string path)
    {
        string id = n == 70 ? "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx" : Id(n);
        long stamp = (long)(Clock.AddHours(-5).AddMilliseconds(n) -
            new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalMilliseconds;
        Execute(db, "INSERT INTO threads VALUES(" + Q(id) + ",'C:\\work\\中文项目\\','synthetic',''," +
            Q(path) + "," + Q(source) + "," + Q(origin) + "," + (n == 66 ? "1" : "0") +
            "," + stamp / 1000 + "," + stamp + "," + stamp + "," +
            (n == 67 ? "'agent'" : "NULL") + "," + (n == 69 ? "'parent'" : "NULL") + ")");
    }

    static void Fixture()
    {
        IntPtr db;
        if (Sql.sqlite3_open_v2(Sql.Bytes(Database), out db, 6, IntPtr.Zero) != 0)
            throw new Exception("Unable to create synthetic database");
        try
        {
            Execute(db, "CREATE TABLE threads(id TEXT,cwd TEXT,title TEXT,name TEXT,rollout_path TEXT,"
                + "source TEXT,thread_source TEXT,archived INT,updated_at INT,updated_at_ms INT,"
                + "recency_at_ms INT,agent_role TEXT,attached_thread_parent_id TEXT)");
            Execute(db, "CREATE TABLE thread_spawn_edges(parent_thread_id TEXT,child_thread_id TEXT)");
            Execute(db, "BEGIN");
            for (int n = 1; n <= 10; n++) Add(db, n, n == 3 ? "cli" : "vscode", "user", Log(n));
            string outside = Path.Combine(Root, "untrusted.jsonl");
            Add(db, 11, "vscode", "user", outside);
            File.WriteAllText(outside, Event("task_started", 1), Utf8);
            Add(db, 12, "vscode", "user", @"\\invalid.invalid\share\blocked.jsonl");
            Add(db, 63, "{\"subagent\":\"other\"}", "other", Log(1));
            Add(db, 64, "vscode", "subagent", Log(1));
            Add(db, 65, "exec", "user", Log(1));
            for (int n = 66; n <= 70; n++) Add(db, n, "vscode", "user", Log(1));
            Execute(db, "INSERT INTO thread_spawn_edges VALUES(" + Q(Id(1)) + "," + Q(Id(68)) + ")");
            Execute(db, "COMMIT");
        }
        finally { Sql.sqlite3_close(db); }
        File.WriteAllText(Index, Label(1, "old") + Label(1, "新版\\u4e2d\\\"文") + "{bad}\n", Utf8);
        // The lifecycle marker is on yesterday's date and > 2 MiB behind recent events.
        File.WriteAllText(Log(1), Event("task_started", 500)
            + Row("response_item", "{\"type\":\"reasoning\",\"unused\":\"" + new string('z', 2600000) + "\"}", 20)
            + Event("token_count", 2), Utf8);
        File.WriteAllText(Log(2), Event("task_started", 3) + Event("task_complete", 1), Utf8);
        File.WriteAllText(Log(3), Event("turn_aborted", 2), Utf8);
        File.WriteAllText(Log(4), Event("exec_approval_request", 4), Utf8);
        File.WriteAllText(Log(5), Event("task_complete", 1900), Utf8);
        File.WriteAllText(Log(6), Event("task_started", 2000), Utf8);
        File.WriteAllText(Log(7), Row("response_item", "{\"type\":\"message\",\"role\":\"assistant\","
            + "\"content\":[{\"type\":\"task_started\",\"text\":\"\\\"\\\\{}\"}],\"phase\":\"final_answer\"}", 4), Utf8);
        File.WriteAllText(Log(8), Row("event_msg", "{\"type\":\"other\",\"nested\":{\"type\":\"task_started\"}}", 1), Utf8);
        File.WriteAllText(Log(9), Event("turn_started", 30) + "{\"timestamp\":\"broken", Utf8);
        // Log 10 intentionally absent.
    }

    static Entry Find(List<Entry> rows, int n) { return rows.Single(r => r.Id == Id(n)); }

    static void MembershipAndState()
    {
        byte[] original = File.ReadAllBytes(Database);
        DateTime stamp = File.GetLastWriteTimeUtc(Database);
        var monitor = Create();
        List<Entry> rows = monitor.Read();
        Check(rows.Count == 12, "exclude child, non-user, attached, archived and invalid ID rows");
        Check(rows[0].Id == Id(1) && rows[1].Id == Id(9), "active first by event time");
        Check(rows[0].State == "running", "backscan previous day across large line");
        Check(rows[0].UpdatedUtc == Clock.AddSeconds(-2) && rows[0].UpdatedUtc.Kind == DateTimeKind.Utc, "real UTC activity");
        Check(rows[0].Title == "新版中\"文", "last matching index rename wins with escaped UTF-8");
        Check(rows[0].Project == "中文项目", "short project name");
        Check(Find(rows, 2).State == "done", "recent completion");
        Check(Find(rows, 3).State == "stopped", "interruption");
        Check(Find(rows, 4).State == "waiting", "approval required");
        Check(Find(rows, 5).State == "idle", "older completion");
        Check(Find(rows, 6).State == "unknown", "stale running signal");
        Check(Find(rows, 7).State == "done", "assistant final after nested items");
        Check(Find(rows, 8).State == "unknown", "ignore nested fake marker");
        Check(Find(rows, 9).State == "running", "ignore partial last line");
        foreach (int n in new[] {10,11,12}) Check(Find(rows, n).State == "unknown", "missing or out of scope path");
        Check(File.GetLastWriteTimeUtc(Database) == stamp && original.SequenceEqual(File.ReadAllBytes(Database)), "read-only database");
        Check(!File.Exists(Database + "-journal"), "no journal created");
        using (var stream = File.Open(Database, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Check(stream.Length > 0, "database handle released");
    }

    static void Updates()
    {
        var monitor = Create();
        var rows = monitor.Read();
        rows[0].State = "tampered";
        Check(monitor.Read()[0].State == "running", "snapshot is independent");
        File.AppendAllText(Index, Label(2, "第二次命名"), Utf8);
        File.AppendAllText(Index, "{\"id\":\"" + Id(4) + "\",\"thread_name\":\"最新名称\",\"updated_at\":\"2026-08-01T22:00:00Z\"}\n"
            + "{\"id\":\"" + Id(4) + "\",\"thread_name\":\"过期名称\",\"updated_at\":\"2026-08-01T20:00:00Z\"}\n", Utf8);
        File.AppendAllText(Log(2), Event("task_started", 0), Utf8);
        rows = monitor.Read();
        Check(rows[0].Id == Id(2) && rows[0].Title == "第二次命名", "rename and restart reflected");
        Check(Find(rows, 4).Title == "最新名称", "prefer latest timestamp when index arrives out of order");
        File.AppendAllText(Log(2), Event("task_complete", 0), Utf8);
        Check(Find(monitor.Read(), 2).State == "done", "newest marker at equal time wins");
        File.WriteAllText(Log(2), Event("turn_aborted", 0), Utf8);
        Check(Find(monitor.Read(), 2).State == "stopped", "truncated/replaced file refreshes");
        File.AppendAllText(Log(4), Event("approval_response", 0), Utf8);
        Check(Find(monitor.Read(), 4).State == "running", "approval resolved");
        File.WriteAllText(Log(10), Row("response_item", "{\"type\":\"function_call\",\"name\":\"request_user_input\"}", 0), Utf8);
        Check(Find(monitor.Read(), 10).State == "waiting", "user input required");
        File.AppendAllText(Log(1), Event("token_count", 1), Utf8);
        Check(Find(monitor.Read(), 1).State == "running", "retain a known marker across metadata-only append");
        File.AppendAllText(Log(1), Event("task_complete", 0), Utf8);
        Check(Find(monitor.Read(), 1).State == "done", "recent terminal event supersedes cached long-running signal");
        now = Clock.AddMinutes(20);
        Check(Find(monitor.Read(), 2).State == "idle", "cached completion ages");
        now = Clock.AddHours(15);
        Check(Find(monitor.Read(), 10).State == "unknown", "old unanswered request no longer appears as current");
        now = Clock;
        File.Delete(Index);
        Check(Find(monitor.Read(), 2).Title == "synthetic", "fallback when the index is no longer present");
    }

    static void LimitsAndFailures()
    {
        Check(!CodexMonitor.ValidId(Guid.Empty.ToString()), "empty Guid");
        Check(!CodexMonitor.ValidId(Id(1) + "/x"), "reject malformed identifier");
        bool failed = false;
        try { new CodexMonitor(Root, Root, () => Clock).Read(); }
        catch (IOException) { failed = true; }
        Check(failed && !File.Exists(Path.Combine(Root, "state_5.sqlite")), "missing database never created");
    }

    static void ChangeFixture(Action<IntPtr> write)
    {
        IntPtr db;
        if (Sql.sqlite3_open_v2(Sql.Bytes(Database), out db, 2, IntPtr.Zero) != 0)
            throw new Exception("Unable to reopen synthetic fixture");
        try
        {
            Execute(db, "BEGIN");
            write(db);
            Execute(db, "COMMIT");
        }
        finally { Sql.sqlite3_close(db); }
    }

    static object PrivateField(CodexMonitor monitor, string name)
    {
        return typeof(CodexMonitor).GetField(name,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(monitor);
    }

    static long Epoch
    {
        get { return (long)(Clock - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; }
    }

    static void RecentConversations()
    {
        ChangeFixture(db => {
            Add(db, 71, "{\"custom\":\"atlas\"}", "chatgpt_handoff", Log(3));
            Add(db, 72, "{\"custom\":\"chatgpt\"}", "user", Log(4));
            Add(db, 73, "vscode", "voice_chat", Log(5));
            Add(db, 74, "vscode", "guardian_review", Log(1));
            Add(db, 75, "cli", "system", Log(1));
            Add(db, 76, "{\"custom\":\"other\"}", "user", Log(1));
            Execute(db, "UPDATE threads SET recency_at_ms=" + (Epoch - 100) + " WHERE id IN (" + Q(Id(71)) + "," + Q(Id(72)) + ")");
            Execute(db, "UPDATE threads SET recency_at_ms=NULL, updated_at_ms=" + (Epoch - 105) + ", cwd='', name='db name' WHERE id=" + Q(Id(73)));
            Execute(db, "UPDATE threads SET recency_at_ms=0, updated_at_ms=NULL, updated_at=" + (Epoch / 1000 - 1) + " WHERE id=" + Q(Id(2)));
            Execute(db, "UPDATE threads SET updated_at_ms=" + Epoch + " WHERE id=" + Q(Id(1)));
        });
        File.WriteAllText(Index, Label(71, "交接") + Label(72, "新对话") + Label(72, "新名称"), Utf8);
        byte[] original = File.ReadAllBytes(Database);
        var monitor = Create();
        var rows = monitor.ReadRecent();
        Check(rows.Count == 15, "include handoff and voice, exclude internal work");
        Check(rows[0].Id == Id(72) && rows[1].Id == Id(71), "stable descending chat ID tie breaker");
        Check(rows[0].Title == "新名称" && rows[1].Title == "交接", "latest chat rename");
        Check(rows[0].Project == "中文项目" && rows[2].Project == "本地", "project end and no folder fallback");
        Check(rows[2].Id == Id(73) && rows[2].Title == "db name", "database display name fallback");
        Check(rows[0].UpdatedUtc == Clock.AddMilliseconds(-100) && rows[0].UpdatedUtc.Kind == DateTimeKind.Utc, "chat timestamp is UTC");
        Check(rows[2].UpdatedUtc == Clock.AddMilliseconds(-105), "missing recency uses update milliseconds");
        Check(rows[3].Id == Id(2) && rows[3].UpdatedUtc == Clock.AddSeconds(-1), "missing milliseconds use legacy seconds");
        Check(rows.Last().Id == Id(1), "new rollout or metadata cannot reorder chat recency");
        Check(rows.All(r => r.State == "unknown"), "no status inferred by chat query");
        Check(((System.Collections.IDictionary)PrivateField(monitor, "cache")).Count == 0, "chat query does not fill rollout cache");
        Check(monitor.Read().Select(r => r.Id).OrderBy(s => s).SequenceEqual(rows.Select(r => r.Id).OrderBy(s => s)),
            "shared user conversation filters");
        rows[0].Title = "mutated";
        Check(monitor.ReadRecent()[0].Title == "新名称", "caller cannot corrupt subsequent results");
        Check(original.SequenceEqual(File.ReadAllBytes(Database)), "chat and task queries leave data unchanged");
        ChangeFixture(db => Execute(db, "UPDATE threads SET archived=1 WHERE id=" + Q(Id(72))));
        Check(monitor.ReadRecent()[0].Id == Id(71), "archive visible immediately on next read");
    }

    static void RecentLimitAndSharedIndex()
    {
        ChangeFixture(db => {
            Execute(db, "UPDATE threads SET archived=1");
            for (int n = 100; n <= 345; n++)
            {
                Add(db, n, "vscode", "user", "");
                Execute(db, "UPDATE threads SET recency_at_ms=" + (Epoch - 10000 + n) +
                    ", updated_at_ms=" + (Epoch - n) + " WHERE id=" + Q(Id(n)));
            }
            Add(db, 70, "vscode", "user", "");
            Execute(db, "UPDATE threads SET recency_at_ms=" + Epoch + " WHERE id LIKE 'xxx%'");
        });
        File.WriteAllText(Index, Label(100, "task only") + Label(345, "recent only"), Utf8);
        var monitor = Create();
        var tasks = monitor.Read();
        var chats = monitor.ReadRecent();
        Check(tasks.Count == 24 && tasks[0].Title == "task only", "task limit and activity sorting unchanged");
        Check(chats.Count == 200 && chats[0].Title == "recent only", "separate 200-chat cap");
        Check(chats.Last().Id == Id(146), "invalid ID never consumes a recent slot");
        Check(chats.Select(r => r.Id).SequenceEqual(Enumerable.Range(146, 200).Reverse().Select(Id)), "full chat order");
        object labels = PrivateField(monitor, "labels");
        monitor.Read();
        Check(Object.ReferenceEquals(labels, PrivateField(monitor, "labels")), "task refresh reuses shared index");
        monitor.ReadRecent();
        Check(Object.ReferenceEquals(labels, PrivateField(monitor, "labels")), "chat refresh reuses shared index");
        File.AppendAllText(Index, Label(345, "renamed after poll"), Utf8);
        Check(monitor.Read()[0].Title == "task only", "title only in task set retained after reindex");
        Check(monitor.ReadRecent()[0].Title == "renamed after poll", "chat-only rename visible after task refresh");
    }

    static void RecentLegacyDatabase()
    {
        ChangeFixture(db => {
            Execute(db, "DROP TABLE threads");
            Execute(db, "DROP TABLE thread_spawn_edges");
            Execute(db, "CREATE TABLE threads(id TEXT, cwd TEXT, title TEXT, archived INT, updated_at INT)");
            Execute(db, "INSERT INTO threads VALUES(" + Q(Id(900)) + ",NULL,'',0," + Epoch / 1000 + ")");
        });
        var chats = Create().ReadRecent();
        Check(chats.Count == 1 && chats[0].UpdatedUtc == Clock, "legacy seconds without rollout or recency columns");
        Check(chats[0].Title == "未命名对话" && chats[0].Project == "本地", "safe missing title and project");
    }
}
