using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;

namespace ThreadGlance
{
    internal static class Jump
    {
        private const uint AssocIsProtocol = 0x1000;
        private const uint AssocAppId = 21;
        private const string CodexApp = "OpenAI.Codex_2p2nqsd0c76g0!App";

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int AssocQueryStringW(uint flags, uint query,
            string association, string extra, [Out] StringBuilder output, ref uint length);

        internal static string BuildUri(string id)
        {
            Guid parsed;
            if (id == null || id.Length != 36 || !Guid.TryParseExact(id, "D", out parsed)
                || parsed == Guid.Empty || !String.Equals(id, parsed.ToString("D"), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("对话编号无效，无法打开。", "id");
            return "codex://threads/" + parsed.ToString("D");
        }

        internal static bool TrustedHandler(int result, string appId)
        {
            return result == 0 && String.Equals(appId, CodexApp, StringComparison.Ordinal);
        }

        public static void Open(string id)
        {
            string uri = BuildUri(id);
            var buffer = new StringBuilder(512);
            uint length = (uint)buffer.Capacity;
            int result = AssocQueryStringW(AssocIsProtocol, AssocAppId, "codex", null, buffer, ref length);
            if (!TrustedHandler(result, buffer.ToString()))
                throw new InvalidOperationException("无法确认此链接由官方 Codex 桌面应用打开，请检查默认应用。");

            // Shell activation may reuse the existing window without returning a process.
            var process = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            if (process != null) process.Dispose();
        }
    }

    internal class Prefs
    {
        public bool Pinned = true, Folded = false, Dark = false, ActiveOnly = false;
        public double Left = double.NaN, Top = double.NaN;
        public bool Hidden = false, Docked = true;
        public bool Compact = true;
        public bool HasWidthPreference { get; private set; }
        public static string SettingsFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ThreadGlance", "appearance.txt");

        private const int MaxBytes = 4096;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        private static bool ExpectedError(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException
                || ex is NotSupportedException || ex is SecurityException;
        }

        // Negative coordinates are valid on secondary monitors. The window code
        // can still clamp this range to the current monitor's actual work area.
        private static bool ValidCoordinate(double n)
        {
            return n >= -65536 && n <= 65536;
        }

        public static Prefs Load(string file)
        {
            var p = new Prefs();
            if (String.IsNullOrWhiteSpace(file)) return p;
            try
            {
                byte[] data = new byte[MaxBytes + 1];
                int count = 0;
                using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    int read;
                    while (count < data.Length && (read = input.Read(data, count, data.Length - count)) > 0)
                        count += read;
                }
                if (count > MaxBytes) return p;
                string text = Utf8.GetString(data, 0, count).TrimStart('\uFEFF');
                foreach (string line in text.Split('\n'))
                {
                    int separator = line.IndexOf('=');
                    if (separator < 1) continue;
                    string key = line.Substring(0, separator).Trim();
                    string value = line.Substring(separator + 1).Trim();
                    bool flag;
                    double coordinate;
                    if (Boolean.TryParse(value, out flag))
                    {
                        switch (key)
                        {
                            case "Pinned": p.Pinned = flag; break;
                            case "Folded": p.Folded = flag; break;
                            case "Dark": p.Dark = flag; break;
                            case "ActiveOnly": p.ActiveOnly = flag; break;
                            case "Hidden": p.Hidden = flag; break;
                            case "Docked": p.Docked = flag; break;
                            case "Compact": p.Compact = flag; p.HasWidthPreference = true; break;
                        }
                    }
                    else if (Double.TryParse(value, NumberStyles.Float, Invariant, out coordinate)
                             && ValidCoordinate(coordinate))
                    {
                        if (key == "Left") p.Left = coordinate;
                        if (key == "Top") p.Top = coordinate;
                    }
                }
                return p;
            }
            catch (Exception ex)
            {
                if (!ExpectedError(ex)) throw;
                return new Prefs();
            }
        }

        public bool Save(string file)
        {
            if (String.IsNullOrWhiteSpace(file)) return false;
            string temporary = null;
            try
            {
                string target = Path.GetFullPath(file);
                string folder = Path.GetDirectoryName(target);
                Directory.CreateDirectory(folder);
                var text = new StringBuilder();
                text.AppendLine("Pinned=" + Pinned);
                text.AppendLine("Folded=" + Folded);
                text.AppendLine("Dark=" + Dark);
                text.AppendLine("ActiveOnly=" + ActiveOnly);
                text.AppendLine("Compact=" + Compact);
                if (Hidden) text.AppendLine("Hidden=True");
                if (!Docked) text.AppendLine("Docked=False");
                if (ValidCoordinate(Left)) text.AppendLine("Left=" + Left.ToString("R", Invariant));
                if (ValidCoordinate(Top)) text.AppendLine("Top=" + Top.ToString("R", Invariant));

                // Prepare a complete replacement before touching a previous file.
                string path = Path.Combine(folder, ".appearance-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    temporary = path;
                    byte[] bytes = Utf8.GetBytes(text.ToString());
                    output.Write(bytes, 0, bytes.Length);
                    output.Flush(true);
                }
                if (File.Exists(target)) File.Replace(temporary, target, null);
                else File.Move(temporary, target);
                temporary = null;
                return true;
            }
            catch (Exception ex)
            {
                if (!ExpectedError(ex)) throw;
                return false;
            }
            finally
            {
                if (temporary != null)
                {
                    try { File.Delete(temporary); }
                    catch (Exception ex) { if (!ExpectedError(ex)) throw; }
                }
            }
        }
    }
}
