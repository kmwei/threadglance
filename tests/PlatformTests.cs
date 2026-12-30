using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace ThreadGlance
{
    internal static class PlatformTests
    {
        private static int checks;

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
            ++checks;
        }

        private static void TestUri()
        {
            const string valid = "12345678-ABCD-4F00-8000-0123456789AB";
            const string app = "OpenAI.Codex_2p2nqsd0c76g0!App";
            Check(Jump.BuildUri(valid) == "codex://threads/" + valid.ToLowerInvariant(), "Canonical URI");
            foreach (string bad in new string[] { null, "", "new", Guid.Empty.ToString("D"),
                valid.Replace("-", ""), "{" + valid + "}", " " + valid, valid + "\n", valid + "?prompt=x",
                valid + "#frag", "https://example.invalid", "codex://threads/" + valid,
                "z" + valid.Substring(1), valid.Replace("-", "/"), valid.Substring(1) + "\0" })
            {
                bool rejected = false;
                try { Jump.BuildUri(bad); }
                catch (ArgumentException) { rejected = true; }
                Check(rejected, "Invalid ID accepted");
            }
            Check(Jump.TrustedHandler(0, app), "Official handler");
            Check(!Jump.TrustedHandler(1, app) && !Jump.TrustedHandler(-1, app), "Non-success status");
            Check(!Jump.TrustedHandler(0, null) && !Jump.TrustedHandler(0, app + ".other")
                  && !Jump.TrustedHandler(0, "ChatGPT.exe"), "Unknown handler");
        }

        private static bool Defaults(Prefs p)
        {
            return p.Pinned && !p.Dark && !p.ActiveOnly && !p.Folded
                && Double.IsNaN(p.Left) && Double.IsNaN(p.Top);
        }

        private static void TestPrefs(string file)
        {
            Check(Defaults(Prefs.Load(null)) && Defaults(Prefs.Load(file)), "Missing settings");
            Check(!new Prefs().Save(null) && !new Prefs().Save(" "), "Empty path");
            var p = new Prefs { Pinned = false, Dark = true, ActiveOnly = true, Folded = true,
                                Left = -83.75, Top = 12.25 };
            Check(p.Save(file), "Create settings");
            Check(File.ReadAllLines(file).Length == 7 && File.ReadAllText(file).Contains("Left=-83.75"),
                "Invariant numeric format and exact field count");
            var loaded = Prefs.Load(file);
            Check(!loaded.Pinned && loaded.Folded && loaded.Dark && loaded.ActiveOnly
                && loaded.Left == p.Left && loaded.Top == p.Top, "Restore preferences");
            Check(loaded.Docked && !loaded.Hidden, "Existing settings open a docked companion");
            Check(loaded.HasWidthPreference && loaded.Compact, "Default compact width");
            File.WriteAllText(file, "Pinned=True\nTop=10\nLeft=2184\n");
            var legacy = Prefs.Load(file);
            Check(legacy.Compact && !legacy.HasWidthPreference && legacy.Left == 2184, "Legacy position migration");
            p.Compact = false;
            Check(p.Save(file) && !Prefs.Load(file).Compact, "Remember wide layout");
            p.Hidden = true; p.Docked = false;
            Check(p.Save(file) && Prefs.Load(file).Hidden && !Prefs.Load(file).Docked, "Companion placement");
            Check(new Prefs().Save(file) && Defaults(Prefs.Load(file)), "Replace existing settings");
            File.WriteAllText(file, "Pinned=?\r\nFolded=True\r\nDark=oops\nLeft=Infinity\nTop=1e99\nignored=abc", Encoding.UTF8);
            var partial = Prefs.Load(file);
            Check(partial.Pinned && partial.Folded && !partial.Dark && Double.IsNaN(partial.Left)
                && Double.IsNaN(partial.Top), "Partial corruption and BOM");
            File.WriteAllBytes(file, new byte[] { 255, 254, 128 });
            Check(Defaults(Prefs.Load(file)), "Invalid UTF8");
            File.WriteAllText(file, "Pinned=False\n" + new string('x', 8192));
            Check(Defaults(Prefs.Load(file)), "Oversized file");
            var invalid = new Prefs { Left = Double.PositiveInfinity, Top = -999999 };
            Check(invalid.Save(file) && Defaults(Prefs.Load(file)), "Do not persist impossible coordinates");
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Check(Defaults(Prefs.Load(file)), "Read failure");
                Check(!p.Save(file), "Write failure");
            }
            Check(Defaults(Prefs.Load(file)), "Failed save preserved previous settings");
            Check(Directory.GetFiles(Path.GetDirectoryName(file)).Length == 1, "No temporary file left");
        }

        public static void Main()
        {
            TestUri();
            string sandbox = Path.Combine(Path.GetTempPath(), "ThreadGlance-test-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(sandbox, "appearance.txt");
            var original = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                TestPrefs(file);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = original;
                if (File.Exists(file)) File.Delete(file);
                if (Directory.Exists(sandbox)) Directory.Delete(sandbox);
            }
            Console.WriteLine("PASS: {0} platform assertions, no navigation.", checks);
        }
    }
}
