using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>Checks linked documentation and catalog coverage without changing assets.</summary>
    static class ProjectMapCheck
    {
        const string MapPath = "Docs/ProjectMap.md";
        const string MenuPrefix = "GoldenMile/";
        static readonly Regex Links = new(@"!?\[[^\]\r\n]*\]\(\s*(?:<(?<target>[^>]+)>|(?<target>[^\s)]+))(?:\s+""[^""]*"")?\s*\)");
        static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

        [MenuItem("GoldenMile/Check Project Map")]
        public static void Run()
        {
            var root = Directory.GetParent(Application.dataPath).FullName;
            var problems = Check(root);
            foreach (var problem in problems) Debug.LogWarning("Project map: " + problem);
            if (problems.Count == 0) Debug.Log("Project map is up to date (links, sections and catalog coverage checked)");
        }

        // No scene or asset access; the same checks can run against isolated fixture directories.
        internal static List<string> Check(string root)
        {
            var problems = CheckLinks(root, new[] { MapPath }, out var linked, out var documents);
            foreach (var spec in new[] {
                ("Assets/Scripts", "*.cs"), ("Assets/Editor", "*.cs"),
                ("Assets/Scenes", "*.unity"), ("Art/Blender", "*.py") })
            {
                var directory = Path.Combine(root, spec.Item1);
                if (!Directory.Exists(directory)) continue;
                foreach (var file in Directory.GetFiles(directory, spec.Item2, SearchOption.AllDirectories))
                    if (!linked.Contains(Path.GetFullPath(file)))
                        problems.Add($"{Relative(root, file)} has no file link in the documents reachable from {MapPath}");
            }
            var text = string.Join("\n", documents.Values);
            var menus = new HashSet<string>(StringComparer.Ordinal);
            foreach (var method in TypeCache.GetMethodsWithAttribute<MenuItem>())
                foreach (var attr in method.GetCustomAttributes(typeof(MenuItem), false).Cast<MenuItem>())
                    if (attr.menuItem.StartsWith(MenuPrefix, StringComparison.Ordinal))
                        menus.Add(StripShortcut(attr.menuItem.Substring(MenuPrefix.Length)));
            foreach (var missing in FindMissing(text, menus.OrderBy(n => n, StringComparer.Ordinal)))
                problems.Add($"menu item '{missing}' is missing from the linked documentation");
            // Bootstrap documents must be valid too, without masking missing catalog coverage.
            problems.AddRange(CheckLinks(root, new[] { "CLAUDE.md", "AGENTS.md" }, out _, out _));
            return problems.Distinct().ToList();
        }

        internal static List<string> CheckLinks(string root, IEnumerable<string> entries,
            out HashSet<string> linked, out Dictionary<string, string> documents)
        {
            root = Path.GetFullPath(root);
            linked = new HashSet<string>(Paths);
            documents = new Dictionary<string, string>(Paths);
            var problems = new List<string>();
            var pending = new Queue<string>(entries.Select(p => Path.GetFullPath(Path.Combine(root, p))));
            while (pending.Count > 0)
            {
                var file = pending.Dequeue();
                if (documents.ContainsKey(file)) continue;
                if (!File.Exists(file))
                {
                    problems.Add($"{Relative(root, file)}: document not found");
                    continue;
                }
                var content = WithoutCode(File.ReadAllText(file));
                documents.Add(file, content);
                foreach (Match match in Links.Matches(content))
                {
                    var target = match.Groups["target"].Value;
                    if (Regex.IsMatch(target, @"^[a-zA-Z][a-zA-Z0-9+.-]*:") || target.StartsWith("//")) continue;
                    var parts = target.Split(new[] { '#' }, 2);
                    var local = Uri.UnescapeDataString(parts[0]);
                    var path = local.Length == 0 ? file : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file), local));
                    var source = $"{Relative(root, file)}:{1 + content.Substring(0, match.Index).Count(c => c == '\n')}";
                    if (!File.Exists(path) && !Directory.Exists(path))
                    {
                        problems.Add($"{source}: link '{target}' does not exist");
                        continue;
                    }
                    linked.Add(path);
                    if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) continue;
                    if (parts.Length == 2 && parts[1].Length > 0 &&
                        !HeadingAnchors(File.ReadAllText(path)).Contains(Uri.UnescapeDataString(parts[1])))
                        problems.Add($"{source}: section '#{parts[1]}' not found in {Relative(root, path)}");
                    if (path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        pending.Enqueue(path);
                }
            }
            return problems;
        }

        internal static HashSet<string> HeadingAnchors(string text)
        {
            var anchors = new HashSet<string>(StringComparer.Ordinal);
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            // Retain inline code text in headings, but ignore headings inside fenced examples.
            foreach (Match heading in Regex.Matches(WithoutFences(text), @"(?m)^ {0,3}#{1,6}\s+(.+?)\s*#*\s*$"))
            {
                var title = Regex.Replace(heading.Groups[1].Value, @"\[([^\]]+)\]\([^)]*\)", "$1");
                title = Regex.Replace(title, @"<[^>]*>", "");
                var slug = new string(title.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ' ').ToArray()).Replace(' ', '-');
                counts.TryGetValue(slug, out var count);
                counts[slug] = count + 1;
                anchors.Add(count == 0 ? slug : slug + "-" + count);
            }
            return anchors;
        }

        static string WithoutFences(string text) => Regex.Replace(text,
            @"(?ms)^ {0,3}(`{3,}|~{3,})[^\r\n]*\r?\n.*?^ {0,3}\1[^\r\n]*(?=\r?$)",
            m => Regex.Replace(m.Value, @"[^\r\n]", " "));

        // Preserve newlines for useful diagnostic locations; ignore example links in code.
        static string WithoutCode(string text) => Regex.Replace(WithoutFences(text),
            @"(`+)([^`\r\n]*?)\1", m => new string(' ', m.Length));

        internal static List<string> FindMissing(string mapText, IEnumerable<string> expected) =>
            expected.Where(name => mapText.IndexOf(name, StringComparison.Ordinal) < 0).ToList();

        static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

        static string StripShortcut(string item)
        {
            var space = item.LastIndexOf(' ');
            if (space < 0 || space == item.Length - 1) return item;
            var c = item[space + 1];
            return c == '%' || c == '#' || c == '&' || c == '_' ? item.Substring(0, space) : item;
        }
    }
}
