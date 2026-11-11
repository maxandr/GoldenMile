using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// GoldenMile > Check Project Map: lists scripts, scenes and GoldenMile menu items that
    /// Docs/ProjectMap.md does not mention. Results go to the Console; a warning per missing name,
    /// a log line when the map is up to date.
    /// </summary>
    static class ProjectMapCheck
    {
        const string MapPath = "Docs/ProjectMap.md"; // relative to the project root
        const string MenuPrefix = "GoldenMile/";

        [MenuItem("GoldenMile/Check Project Map")]
        public static void Run()
        {
            var root = Directory.GetParent(Application.dataPath).FullName;
            var mapFile = Path.Combine(root, MapPath);
            if (!File.Exists(mapFile))
            {
                Debug.LogError($"Project map: {MapPath} not found");
                return;
            }
            var map = File.ReadAllText(mapFile);

            var problems = 0;

            // Scripts are written in the map as `Name`.
            var scripts = new List<string>();
            foreach (var dir in new[] { "Assets/Scripts", "Assets/Editor" })
            {
                var full = Path.Combine(root, dir);
                if (!Directory.Exists(full)) continue;
                foreach (var file in Directory.GetFiles(full, "*.cs", SearchOption.AllDirectories))
                    scripts.Add(Path.GetFileNameWithoutExtension(file));
            }
            foreach (var name in FindMissing(map, scripts.Distinct().Select(n => $"`{n}`")))
            {
                Debug.LogWarning($"Project map: script '{name.Trim('`')}' is not in {MapPath}");
                problems++;
            }

            // Scenes: plain substring.
            var scenesDir = Path.Combine(root, "Assets/Scenes");
            if (Directory.Exists(scenesDir))
            {
                var scenes = Directory.GetFiles(scenesDir, "*.unity", SearchOption.AllDirectories)
                    .Select(Path.GetFileNameWithoutExtension);
                foreach (var name in FindMissing(map, scenes))
                {
                    Debug.LogWarning($"Project map: scene '{name}' is not in {MapPath}");
                    problems++;
                }
            }

            // Menu items: plain substring, without prefix and shortcut.
            var items = new HashSet<string>();
            foreach (var method in TypeCache.GetMethodsWithAttribute<MenuItem>())
            {
                foreach (var attr in method.GetCustomAttributes(typeof(MenuItem), false).Cast<MenuItem>())
                {
                    if (!attr.menuItem.StartsWith(MenuPrefix, StringComparison.Ordinal)) continue;
                    items.Add(StripShortcut(attr.menuItem.Substring(MenuPrefix.Length)));
                }
            }
            foreach (var name in FindMissing(map, items.OrderBy(n => n, StringComparer.Ordinal)))
            {
                Debug.LogWarning($"Project map: menu item '{name}' is not in {MapPath}");
                problems++;
            }

            if (problems == 0) Debug.Log("Project map is up to date");
        }

        /// <summary>Pure, testable: returns the names from <paramref name="expected"/> that do not occur in <paramref name="mapText"/>.</summary>
        internal static List<string> FindMissing(string mapText, IEnumerable<string> expected)
        {
            var missing = new List<string>();
            foreach (var name in expected)
            {
                if (mapText.IndexOf(name, StringComparison.Ordinal) < 0) missing.Add(name);
            }
            return missing;
        }

        // "Fullscreen Game View _F11" -> "Fullscreen Game View"
        static string StripShortcut(string item)
        {
            var space = item.LastIndexOf(' ');
            if (space < 0 || space == item.Length - 1) return item;
            var c = item[space + 1];
            return c == '%' || c == '#' || c == '&' || c == '_' ? item.Substring(0, space) : item;
        }
    }
}
