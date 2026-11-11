using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;

// Run in an open editor: unity command script eval --file Tools/VerifyProjectDocs.cs --json
// Fixtures live under Temp and never modify project documentation, scenes or assets.
var checker = AppDomain.CurrentDomain.GetAssemblies()
    .Select(a => a.GetType("GoldenMile.EditorTools.ProjectMapCheck")).First(t => t != null);
var flags = BindingFlags.Static | BindingFlags.NonPublic;
var root = Directory.GetParent(UnityEngine.Application.dataPath).FullName;
var check = checker.GetMethod("Check", flags);
var problems = (List<string>)check.Invoke(null, new object[] { root });
UnityEngine.Debug.Log("DOCUMENTATION CHECK: " + problems.Count + " problems\n" + string.Join("\n", problems));
if (problems.Count != 0) throw new Exception("Project documentation contains broken links or missing catalog entries.");

var fixture = Path.Combine(root, "Temp", "ProjectMapValidation", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(fixture, "Docs"));
Directory.CreateDirectory(Path.Combine(fixture, "Assets", "Scripts"));
File.WriteAllText(Path.Combine(fixture, "Assets", "Scripts", "Example.cs"), "// fixture");
File.WriteAllText(Path.Combine(fixture, "CLAUDE.md"), "[Rules](AGENTS.md)");
File.WriteAllText(Path.Combine(fixture, "AGENTS.md"), "[Map](Docs/ProjectMap.md)");
var map = Path.Combine(fixture, "Docs", "ProjectMap.md");
var system = Path.Combine(fixture, "Docs", "System.md");
File.WriteAllText(system, "# System\n\n## Valid `heading`\n\n[Map](ProjectMap.md)\n");
var valid = "# Map\n\n[System](System.md#valid-heading)\n[Code](../Assets/Scripts/Example.cs)\n[External](https://example.invalid/)\n`[Example](missing-inline.md)`\n```md\n[Example](missing-fenced.md)\n```\n";
var tests = 0;
Func<List<string>> links = () => {
    var args = new object[] { fixture, new[] { "Docs/ProjectMap.md" }, null, null };
    return (List<string>)checker.GetMethod("CheckLinks", flags).Invoke(null, args);
};
Action<bool, string> expect = (condition, name) => {
    if (!condition) throw new Exception("Documentation fixture failed: " + name);
    tests++;
};
File.WriteAllText(map, valid);
expect(links().Count == 0, "valid relative file and heading, cycles, external URLs and code examples");
File.AppendAllText(map, "\n[Missing](missing.md)\n");
expect(links().Any(p => p.Contains("link 'missing.md' does not exist")), "missing file and source location");
File.WriteAllText(map, valid + "\n[Wrong](System.md#wrong-heading)\n");
expect(links().Any(p => p.Contains("section '#wrong-heading'")), "missing heading");
File.WriteAllText(map, valid.Replace("[Code](../Assets/Scripts/Example.cs)", ""));
var missingEntry = (List<string>)check.Invoke(null, new object[] { fixture });
expect(missingEntry.Any(p => p.Contains("Assets/Scripts/Example.cs has no file link")), "missing catalog entry");
File.WriteAllText(map, valid);
var restored = (List<string>)check.Invoke(null, new object[] { fixture });
expect(!restored.Any(p => p.Contains("Example.cs has no file link")), "restored catalog entry");
File.WriteAllText(Path.Combine(fixture, "Docs", "Space Name.md"), "# Space Name\n");
File.AppendAllText(map, "\n[Space](Space%20Name.md#space-name)\n[Self](#map)\n");
expect(links().Count == 0, "URL-encoded paths and same-file heading");
var anchors = (HashSet<string>)checker.GetMethod("HeadingAnchors", flags).Invoke(null,
    new object[] { "# Repeated\n\n# Repeated\n\n```md\n# Ignored\n```\n" });
expect(anchors.Contains("repeated-1") && !anchors.Contains("ignored"), "duplicate headings and fenced headings");
UnityEngine.Debug.Log("DOCUMENTATION FIXTURES: " + tests + " passed; fixture files are under Temp only.");
