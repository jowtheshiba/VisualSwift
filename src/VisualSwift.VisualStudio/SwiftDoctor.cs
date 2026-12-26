using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace VisualSwift
{
    internal static class SwiftDoctor
    {
        internal static async Task<string> CheckAsync(string bin, string linter, CancellationToken token)
        {
            var report = new List<string>();
            async Task CheckToolAsync(string label, Func<Task<string>> run, string advice, bool optional = false)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var detail = await run().ConfigureAwait(false);
                    report.Add("[OK] " + label + " — " + detail.Trim().Split('\n')[0].Trim());
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception error)
                {
                    report.Add((optional ? "[Optional] " : "[Check] ") + label + " — " + error.Message.Trim() + Environment.NewLine + advice);
                }
            }

            Task<string> ProbeAsync(string name, string args)
            {
                var path = Path.Combine(bin, name);
                if (!File.Exists(path)) throw new FileNotFoundException("Missing " + name);
                return SwiftEditorTools.RunAsync(path, args, bin, token);
            }

            const string repair = "Select a complete Windows Swift toolchain on the Toolchain page.";
            if (string.IsNullOrWhiteSpace(bin))
                report.Add("[Check] No Swift toolchain found. " + repair);
            else
            {
                if (File.Exists(Path.Combine(bin, "usr", "bin", "swift.exe"))) bin = Path.Combine(bin, "usr", "bin");
                report.Add(bin);
                await CheckToolAsync("Swift", () => ProbeAsync("swift.exe", "--version"), repair);
                await CheckToolAsync("SwiftPM", () => ProbeAsync("swift.exe", "package --version"), repair);
                await CheckToolAsync("SourceKit-LSP", async () =>
                {
                    await ProbeAsync("sourcekit-lsp.exe", "--help").ConfigureAwait(false);
                    return "Language server can start.";
                }, repair);
                await CheckToolAsync("Formatter", () => ProbeAsync("swift-format.exe", "--version"), repair, true);
                await CheckToolAsync("LLDB", async () =>
                {
                    if (!File.Exists(Path.Combine(bin, "lld-link.exe"))) throw new FileNotFoundException("Missing lld-link.exe");
                    await ProbeAsync("lldb-dap.exe", "--help").ConfigureAwait(false);
                    return "lldb-dap can start and lld-link is present.";
                }, "Install lldb-dap and lld-link for F5 debugging.", true);
                await CheckToolAsync("MSVC and Windows SDK", () =>
                {
                    if (!File.Exists(Path.Combine(bin, "swiftc.exe"))) throw new FileNotFoundException("Missing swiftc.exe");
                    var info = new ProcessStartInfo { UseShellExecute = false };
                    SwiftWindowsEnvironment.Apply(info, bin);
                    var libs = (info.EnvironmentVariables["LIB"] ?? "").Split(';');
                    foreach (var name in new[] { "msvcrt.lib", "kernel32.lib", "ucrt.lib" })
                        if (!libs.Any(path => File.Exists(Path.Combine(path, name)))) throw new FileNotFoundException("Missing " + name);
                    return Task.FromResult(info.EnvironmentVariables["VSCMD_ARG_TGT_ARCH"] + " " + info.EnvironmentVariables["WindowsSDKVersion"]?.TrimEnd('\\'));
                }, "Install Desktop development with C++ and the matching Windows SDK in Visual Studio Installer.");
            }
            await CheckToolAsync("Swift SDK", () =>
            {
                var sdk = Environment.GetEnvironmentVariable("SDKROOT");
                if (string.IsNullOrWhiteSpace(sdk) || !File.Exists(Path.Combine(sdk, "SDKSettings.json")))
                    throw new DirectoryNotFoundException("SDKROOT is unset or does not point to a Windows Swift SDK.");
                return Task.FromResult(sdk);
            }, "Set SDKROOT to the Windows.sdk folder and restart Visual Studio.");
            await CheckToolAsync("SwiftLint", () =>
            {
                var path = SwiftEditorTools.FindLinter(linter);
                return SwiftEditorTools.RunAsync(path, "version", Path.GetDirectoryName(path), token);
            }, "Choose swiftlint.exe on the Editor page to use lint on save.", true);
            return string.Join(Environment.NewLine + Environment.NewLine, report);
        }
    }
}
