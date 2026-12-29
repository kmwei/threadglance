// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using ThreadGlance;

class SidebarTests
{
    static void Check(bool test, string reason)
    {
        if (!test) throw new Exception(reason);
    }

    static SidebarRow Mock(string scope, int number, string title)
    {
        return new SidebarRow {
            Key = SidebarReader.Key(scope, new int[] { 42, number }, title),
            Title = title
        };
    }

    static void MatchTests()
    {
        SidebarRow first = Mock("A", 12, "重复"), second = Mock("A", 13, "重复");
        var live = new List<SidebarRow> { second, first };
        Check(SidebarReader.Match(live, Mock("A", 12, "重复")) == 1, "reorder");
        Check(SidebarReader.Match(live, second) == 0, "duplicate title");
        Check(SidebarReader.Match(live, Mock("B", 12, "重复")) == -1, "scope changed");
        Check(SidebarReader.Match(live, Mock("A", 14, "重复")) == -1, "runtime changed");
        SidebarReader.MarkCurrent(live, "重复");
        Check(live.All(r => !r.Current), "do not guess a duplicate");
        live.Add(Mock("A", 17, "Unique"));
        SidebarReader.MarkCurrent(live, "unique");
        Check(live.All(r => !r.Current), "case sensitive");
        SidebarReader.MarkCurrent(live, "Unique");
        Check(live[2].Current && live.Count(r => r.Current) == 1, "unique project copy");
        Check(SidebarReader.Match(live, Mock("A", 12, "重复 ")) == -1, "renamed");
        Check(SidebarReader.Match(live, null) == -1, "missing row");
        var stale = Mock("A", 12, "重复");
        stale.Title = "重";
        Check(SidebarReader.Match(live, stale) == -1, "changed title");
        live.Add(Mock("A", 12, "重复"));
        Check(SidebarReader.Match(live, first) == -1, "ambiguous identity");
        Check(SidebarReader.Selected("x=1;current=page;other=false"), "current page");
        Check(!SidebarReader.Selected("notcurrent=page;current=false"), "not current");
        Check(!SidebarReader.Selected(null), "missing aria");
        double[] area = { 8, 150, 412, 1600 };
        Check(SidebarReader.MainButton(area, new double[] { 8, 1750, 412, 30 }), "regular row");
        Check(!SidebarReader.MainButton(area, new double[] { 366, 150, 20, 20 }), "menu");
        Check(!SidebarReader.MainButton(area, new double[] { 392, 150, 20, 20 }), "archive");
        Check(!SidebarReader.MainButton(area, new double[] { 8, 150, 412, 0 }), "hidden");
    }

    // Optional read-only local smoke check. Never print the names or identifiers.
    static int ReadOnly()
    {
        var reader = new SidebarReader();
        var previous = new HashSet<string>();
        for (int i = 0; i < 4; i++)
        {
            var watch = Stopwatch.StartNew();
            var result = reader.Read();
            watch.Stop();
            if (result == null) {
                Console.WriteLine("Sidebar unavailable in {0} ms", watch.ElapsedMilliseconds);
                return 1;
            }
            Console.WriteLine("Read {0} ms; rows={1}, unique={2}, current={3}, same={4}",
                watch.ElapsedMilliseconds, result.Count, result.Select(r => r.Key).Distinct().Count(),
                result.Count(r => r.Current), result.Count(r => previous.Contains(r.Key)));
            previous = new HashSet<string>(result.Select(r => r.Key));
            if (i == 3)
            {
                watch.Restart();
                bool ok = reader.CanResolve(result.FirstOrDefault(r => r.Current) ?? result[0]);
                Console.WriteLine("Read-only resolve={0}, {1} ms", ok, watch.ElapsedMilliseconds);
                if (!ok) return 1;
            }
            Thread.Sleep(180);
        }
        return 0;
    }

    [MTAThread]
    static int Main(string[] args)
    {
        MatchTests();
        Console.WriteLine("Sidebar tests passed.");
        return args.Length == 1 && args[0] == "--read" ? ReadOnly() : 0;
    }
}
