using Newtonsoft.Json.Linq;
using VisualSwift;

internal static class EditorChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    public static async Task RunAsync(SwiftSettings settings, string bin, string workspace, string linter)
    {
        var defaults = settings.ReadEditor(workspace);
        Check(!defaults.Format && !defaults.Lint && defaults.AllSymbols, "Editor defaults failed.");
        settings.SaveLinter(linter);
        settings.SaveEditor(new EditorOptions { Format = true, Variables = false }, null);
        settings.SaveEditor(new EditorOptions { Lint = true, Functions = false }, workspace);
        var local = settings.ReadEditor(workspace);
        Check(local.Workspace && !local.Format && local.Lint && local.Variables && !local.Functions && local.Linter == linter, "Editor override failed.");
        settings.SaveEditor(null, workspace);
        var global = settings.ReadEditor(workspace);
        Check(!global.Workspace && global.Format && !global.Lint && !global.Variables && global.Functions, "Global editor fallback failed.");
        settings.SaveEditor(null, null);
        Check(!settings.ReadInlayHints(workspace).Parameters && settings.Read(workspace).Scope == "Global", "Editor settings overwrote other settings.");

        string[] legend = ["struct", "method", "property", "parameter"];
        var data = JArray.Parse("[0,2,3,0,1, 0,5,2,2,0, 0,4,2,1,4, 2,7,2,3,0, 1,3,3,2,0, 0,4,3,0,0]");
        var expected = JArray.Parse("[0,2,3,0,1, 0,9,2,1,4, 3,7,3,0,0]");
        Check(JToken.DeepEquals(global.FilterSymbols(data, legend), expected), "Semantic coordinates or modifiers changed.");
        Check(new EditorOptions { Types = false, Variables = false, Functions = false }.FilterSymbols(data, legend).Count == 0, "Disabled highlighting emitted symbols.");
        Check(new EditorOptions().FilterSymbols(new JArray(1), legend).Count == 0, "Incomplete semantic data accepted.");

        var file = Path.Combine(workspace, "Проверка с пробелами.swift");
        const string source = "func greet(){\r\nprint(\"Привет 🐦\")\r\n}\r\n";
        await File.WriteAllTextAsync(file, source);
        await File.WriteAllTextAsync(Path.Combine(workspace, ".swift-format"), """{"indentation":{"spaces":4}}""");
        var result = await SwiftEditorTools.FormatAsync(bin, file, source, CancellationToken.None);
        Check(result == "func greet() {\r\n    print(\"Привет 🐦\")\r\n}\r\n", "Formatting failed: " + result);
        Check(await File.ReadAllTextAsync(file) == source, "Formatter changed the file on disk.");
        var lf = result.Replace("\r\n", "\n");
        Check(await SwiftEditorTools.FormatAsync(bin, file, lf, CancellationToken.None) == lf, "LF or idempotence failed.");
        var issues = SwiftEditorTools.ParseIssues("""[{"line":3,"character":7,"severity":"Error","rule_id":"foo","reason":"Bad"},{"line":1,"severity":"Warning"}]""");
        Check(issues.Length == 2 && issues[0].Error && issues[0].Line == 2 && issues[0].Column == 6 && !issues[1].Error && issues[1].Column == 0, "Lint coordinates or severity incorrect.");
        if (linter != null)
        {
            await File.WriteAllTextAsync(Path.Combine(workspace, ".swiftlint.yml"), "only_rules:\n  - trailing_whitespace\ntrailing_whitespace:\n  severity: error\n");
            await File.WriteAllTextAsync(file, "let value = 1   \n");
            var violations = await SwiftEditorTools.LintAsync(linter, workspace, file, CancellationToken.None);
            Check(violations.Length == 1 && violations[0].Error && violations[0].Message.Contains("trailing_whitespace"), "SwiftLint did not use the workspace configuration.");
            await File.WriteAllTextAsync(file, "let value = 1\n");
            Check((await SwiftEditorTools.LintAsync(linter, workspace, file, CancellationToken.None)).Length == 0, "Clean file still has SwiftLint issues.");
        }
        var report = await SwiftDoctor.CheckAsync(bin, linter, CancellationToken.None);
        Console.WriteLine(report);
        Check(!report.Contains("[Check]") && report.Contains("[OK] LLDB") && (linter == null || report.Contains("[OK] SwiftLint")), "Environment check failed.");
        var missing = await SwiftDoctor.CheckAsync(Path.Combine(workspace, "missing"), "relative.exe", CancellationToken.None);
        Check(missing.Contains("[Check] Swift") && missing.Contains("[Optional] SwiftLint"), "Missing tool diagnostics failed.");
        Console.WriteLine("Editor checks passed.");
    }
}
