using System.Text;
using System.Text.Json;

namespace BomDoctor;

public sealed record FileScanResult(string File, List<string> Issues, bool StrippedBom);

public static class Program
{
    private static readonly HashSet<char> InvisibleChars = new()
    {
        '\u200B', '\u200C', '\u200D', '\u202A', '\u202B', '\u202C',
        '\u202D', '\u202E', '\u2066', '\u2067', '\u2068', '\u2069', '\u00A0'
    };

    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "bin", "obj", "__pycache__", ".venv", "venv", "dist", "build", "target", ".next", "vendor"
    };

    public static List<string> ScanFile(string path)
    {
        var issues = new List<string>();
        byte[] bytes = File.ReadAllBytes(path);

        bool hasUtf8Bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        if (hasUtf8Bom) issues.Add("UTF8_BOM");

        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
        {
            issues.Add("UTF32_LE_BOM");
            return issues;
        }
        if (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
        {
            issues.Add("UTF32_BE_BOM");
            return issues;
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            issues.Add("UTF16_LE_BOM");
            return issues;
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            issues.Add("UTF16_BE_BOM");
            return issues;
        }

        if (bytes.Contains((byte)0)) return issues; // binary skip

        string text = Encoding.UTF8.GetString(bytes);
        bool hasCrlf = text.Contains("\r\n");
        string withoutCrlf = text.Replace("\r\n", "");
        bool hasLf = withoutCrlf.Contains('\n');
        bool hasCr = withoutCrlf.Contains('\r');

        int eolKinds = (hasCrlf ? 1 : 0) + (hasLf ? 1 : 0) + (hasCr ? 1 : 0);
        if (eolKinds > 1) issues.Add("MIXED_EOL");
        else if (hasCr) issues.Add("CR_ONLY");

        int line = 1;
        var seenInvisible = new HashSet<string>();
        foreach (char c in text)
        {
            if (c == '\n')
            {
                line++;
                continue;
            }
            if (InvisibleChars.Contains(c))
            {
                string tag = $"INVISIBLE_U+{(int)c:X4}@L{line}";
                if (seenInvisible.Add(tag)) issues.Add(tag);
            }
        }
        return issues;
    }

    public static bool StripUtf8Bom(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            File.WriteAllBytes(path, bytes[3..]);
            return true;
        }
        return false;
    }

    private static IEnumerable<string> EnumerateTarget(string target)
    {
        if (File.Exists(target))
        {
            yield return target;
            yield break;
        }
        foreach (var entry in Directory.EnumerateFileSystemEntries(target))
        {
            string name = Path.GetFileName(entry);
            if (Directory.Exists(entry))
            {
                if (Skip.Contains(name)) continue;
                foreach (var sub in EnumerateTarget(entry)) yield return sub;
            }
            else yield return entry;
        }
    }

    private static int RunSelfTest()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"bom_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            // 1. UTF-8 BOM + mixed EOL + invisible U+200B on line 3
            string f1 = Path.Combine(dir, "bad.py");
            var content = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("a=1\r\nb=2\nc=\u200B3\n")).ToArray();
            File.WriteAllBytes(f1, content);
            var issues1 = ScanFile(f1);
            if (!issues1.Contains("UTF8_BOM") || !issues1.Contains("MIXED_EOL") || !issues1.Contains("INVISIBLE_U+200B@L3"))
                throw new Exception($"Missing expected issues in bad.py: {string.Join(',', issues1)}");

            // 2. Strip UTF-8 BOM safely
            if (!StripUtf8Bom(f1) || ScanFile(f1).Contains("UTF8_BOM"))
                throw new Exception("StripUtf8Bom failed");

            // 3. UTF-16 LE BOM detection (even though UTF-16 contains null bytes)
            string f2 = Path.Combine(dir, "utf16.txt");
            File.WriteAllBytes(f2, new byte[] { 0xFF, 0xFE, (byte)'a', 0x00 });
            if (!ScanFile(f2).Contains("UTF16_LE_BOM"))
                throw new Exception("Missing UTF16_LE_BOM");

            // 4. Classic CR-only detection
            string f3 = Path.Combine(dir, "cr.txt");
            File.WriteAllBytes(f3, Encoding.UTF8.GetBytes("a\rb\r"));
            if (!ScanFile(f3).Contains("CR_ONLY"))
                throw new Exception("Missing CR_ONLY");

            // 5. Binary file skipped cleanly
            string f4 = Path.Combine(dir, "bin.dat");
            File.WriteAllBytes(f4, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00, 0x01 });
            if (ScanFile(f4).Count != 0)
                throw new Exception("Binary file should return 0 issues");

            // 6. Clean file returns 0 issues
            string f5 = Path.Combine(dir, "clean.cs");
            File.WriteAllText(f5, "Console.WriteLine(\"ok\");\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (ScanFile(f5).Count != 0)
                throw new Exception("Clean file should return 0 issues");

            Console.WriteLine("ALL bomdoctor SELF-TESTS PASSED (6/6).");
            return 0;
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    public static int Main(string[] args)
    {
        if (args.Length == 0 || args.Contains("-h") || args.Contains("--help"))
        {
            Console.WriteLine(@"bomdoctor - detect UTF BOMs, mixed/CR line endings, and hidden zero-width/bidi Unicode chars

Usage:
  bomdoctor <file-or-dir>... [--strip-bom] [--json]
  bomdoctor self-test");
            return 0;
        }
        if (args[0] == "self-test") return RunSelfTest();

        bool asJson = args.Contains("--json");
        bool stripBom = args.Contains("--strip-bom");
        var targets = args.Where(a => !a.StartsWith('-')).ToArray();
        if (targets.Length == 0)
        {
            Console.Error.WriteLine("bomdoctor: provide at least one file or directory");
            return 2;
        }

        foreach (var t in targets)
        {
            if (!File.Exists(t) && !Directory.Exists(t))
            {
                Console.Error.WriteLine($"bomdoctor: path not found: {t}");
                return 2;
            }
        }

        int total = 0;
        var results = new List<FileScanResult>();
        foreach (var t in targets)
        {
            foreach (var file in EnumerateTarget(t))
            {
                var issues = ScanFile(file);
                bool stripped = false;
                if (stripBom && issues.Contains("UTF8_BOM"))
                {
                    stripped = StripUtf8Bom(file);
                }
                if (issues.Count > 0)
                {
                    total += issues.Count;
                    results.Add(new FileScanResult(file, issues, stripped));
                }
            }
        }

        if (asJson)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { issueCount = total, files = results }, new JsonSerializerOptions { WriteIndented = true }));
        }
        else
        {
            foreach (var r in results)
            {
                string suffix = r.StrippedBom ? " [BOM STRIPPED]" : "";
                Console.WriteLine($"[WARN] {r.File}: {string.Join(", ", r.Issues)}{suffix}");
            }
            Console.WriteLine(total == 0 ? "bomdoctor: OK" : $"bomdoctor: {total} issue(s) found");
        }
        return total > 0 ? 1 : 0;
    }
}
