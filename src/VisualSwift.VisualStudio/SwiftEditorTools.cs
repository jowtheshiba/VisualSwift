using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace VisualSwift
{
    internal sealed class SwiftLintIssue
    {
        public string Message;
        public int Line, Column;
        public bool Error;
    }

    internal static class SwiftEditorTools
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        internal static string FindLinter(string configured)
        {
            if (!string.IsNullOrWhiteSpace(configured))
            {
                if (!IsAbsolute(configured) || !configured.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(configured))
                    throw new FileNotFoundException("Choose an absolute path to swiftlint.exe in Swift > Editor.");
                return configured;
            }
            foreach (var item in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                var folder = item.Trim().Trim('"');
                if (!IsAbsolute(folder)) continue;
                var path = Path.Combine(folder, "swiftlint.exe");
                if (File.Exists(path)) return path;
            }
            throw new FileNotFoundException("SwiftLint was not found. Add swiftlint.exe to PATH or select it in Swift > Editor.");
        }

        private static bool IsAbsolute(string path) =>
            (path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/'))
            || path.StartsWith(@"\\", StringComparison.Ordinal);

        internal static async Task<string> FormatAsync(string bin, string file, string source, CancellationToken token)
        {
            var formatter = Path.Combine(bin, "swift-format.exe");
            if (!File.Exists(formatter)) throw new FileNotFoundException("The selected toolchain does not contain swift-format.exe.");
            var directory = new DirectoryInfo(Path.GetDirectoryName(file));
            var arguments = "format --assume-filename \"" + file + "\"";
            for (var folder = directory; folder != null; folder = folder.Parent)
            {
                var config = Path.Combine(folder.FullName, ".swift-format");
                if (!File.Exists(config)) continue;
                arguments += " --configuration \"" + config + "\"";
                break;
            }

            var formatted = await RunAsync(formatter, arguments + " -", directory.FullName, token, 2500, source).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(formatted) && !string.IsNullOrWhiteSpace(source))
                throw new InvalidDataException("swift-format returned empty output.");
            var lf = source.IndexOf('\n');
            var crlf = lf < 0 ? Environment.NewLine == "\r\n" : lf > 0 && source[lf - 1] == '\r';
            formatted = formatted.Replace("\r\n", "\n");
            return crlf ? formatted.Replace("\n", "\r\n") : formatted;
        }

        internal static async Task<SwiftLintIssue[]> LintAsync(string configured, string workspace, string file, CancellationToken token)
        {
            var json = await RunAsync(FindLinter(configured), "lint --quiet --reporter json --force-exclude \"" + file + "\"",
                workspace ?? Path.GetDirectoryName(file), token, 20000, lint: true).ConfigureAwait(false);
            return ParseIssues(json);
        }

        internal static SwiftLintIssue[] ParseIssues(string json) => JArray.Parse(json).Select(item => new SwiftLintIssue
        {
            Error = string.Equals((string)item["severity"], "error", StringComparison.OrdinalIgnoreCase),
            Line = Math.Max(0, ((int?)item["line"] ?? 1) - 1),
            Column = Math.Max(0, ((int?)item["character"] ?? 1) - 1),
            Message = "SwiftLint [" + (string)item["rule_id"] + "] " + (string)item["reason"]
        }).ToArray();

        internal static async Task<string> RunAsync(string executable, string arguments, string folder,
            CancellationToken token, int milliseconds = 5000, string input = null, bool lint = false)
        {
            token.ThrowIfCancellationRequested();
            var info = new ProcessStartInfo(executable, arguments)
            {
                WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Utf8, StandardErrorEncoding = Encoding.UTF8
            };
            using (var process = new Process { StartInfo = info, EnableRaisingEvents = true })
            using (var job = new SwiftProcessJob())
            using (var timer = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                var exit = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                process.Exited += (_, __) => exit.TrySetResult(true);
                process.Start();
                job.Attach(process);
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                var completed = Task.WhenAll(stdout, stderr, exit.Task, WriteInputAsync(process, input));
                var timeout = Task.Delay(milliseconds, timer.Token);
                if (await Task.WhenAny(completed, timeout).ConfigureAwait(false) != completed)
                {
                    job.Dispose();
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException(Path.GetFileName(executable) + " timed out.");
                }
                timer.Cancel();
                await completed.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var output = await stdout.ConfigureAwait(false);
                // SwiftLint exits with 2 for error-level violations, but still produces a report.
                if (process.ExitCode != 0 && !(lint && process.ExitCode == 2 && output.TrimStart().StartsWith("[", StringComparison.Ordinal)))
                    throw new InvalidOperationException(Path.GetFileName(executable) + " exited with code " + process.ExitCode + ". " + (await stderr.ConfigureAwait(false)).Trim());
                return output;
            }
        }

        private static async Task WriteInputAsync(Process process, string input)
        {
            using (var stream = process.StandardInput.BaseStream)
            {
                if (input == null) return;
                var bytes = Utf8.GetBytes(input);
                await stream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
            }
        }
    }
}
