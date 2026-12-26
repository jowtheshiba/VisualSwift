using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.Win32;

namespace VisualSwift
{
    internal sealed partial class SwiftWindowControl
    {
        private readonly CheckBox formatSave = Toggle("Format Swift files on save");
        private readonly CheckBox lintSave = Toggle("Run SwiftLint after saving");
        private readonly CheckBox colorTypes = Toggle("Types, protocols and namespaces");
        private readonly CheckBox colorFunctions = Toggle("Methods, functions and macros");
        private readonly CheckBox colorVariables = Toggle("Variables, parameters, properties and enum cases");
        private readonly ComboBox editorScope = new ComboBox { MinWidth = 120, Margin = new Thickness(0, 6, 6, 0) };
        private readonly TextBox linterPath = new TextBox { MinWidth = 220 };
        private readonly TextBlock editorStatus = Label();
        private readonly TextBox report = new TextBox
        {
            TextWrapping = TextWrapping.Wrap, IsReadOnly = true, BorderThickness = new Thickness(0),
            Margin = new Thickness(0, 12, 0, 0)
        };

        private static CheckBox Toggle(string text)
        {
            var control = new CheckBox { Content = text, Margin = new Thickness(0, 5, 0, 5) };
            control.SetResourceReference(ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
            return control;
        }

        private void AddEditorPages()
        {
            var editor = Page("Editor");
            editor.Children.Add(formatSave);
            editor.Children.Add(lintSave);
            editor.Children.Add(new TextBlock { Text = "SwiftLint reports issues in Error List. Formatting uses the nearest .swift-format file.", TextWrapping = TextWrapping.Wrap });
            Heading(editor, "Semantic highlighting");
            editor.Children.Add(colorTypes);
            editor.Children.Add(colorFunctions);
            editor.Children.Add(colorVariables);
            editor.Children.Add(new TextBlock { Text = "Changing these options restarts SourceKit-LSP. Clear all three to use syntax highlighting alone.", TextWrapping = TextWrapping.Wrap });
            Heading(editor, "SwiftLint executable");
            editor.Children.Add(new TextBlock { Text = "Global path for all projects. Leave blank to search PATH.", TextWrapping = TextWrapping.Wrap });
            foreach (var box in new[] { linterPath, report })
            {
                box.SetResourceReference(BackgroundProperty, EnvironmentColors.ToolWindowBackgroundBrushKey);
                box.SetResourceReference(ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
            }
            editor.Children.Add(linterPath);
            Button(Row(editor), "Browse...", _ =>
            {
                var dialog = new OpenFileDialog { Title = "Choose SwiftLint", Filter = "SwiftLint (swiftlint.exe)|swiftlint.exe" };
                if (dialog.ShowDialog() == true) linterPath.Text = dialog.FileName;
                return Task.CompletedTask;
            });
            Heading(editor, "Save editor settings");
            editorScope.Items.Add("Global");
            editorScope.Items.Add("Workspace");
            var row = Row(editor);
            row.Children.Add(editorScope);
            Button(row, "Apply", token => SaveEditorAsync(false, token));
            Button(row, "Use Global", token => SaveEditorAsync(true, token));
            editor.Children.Add(editorStatus);

            var doctor = Page("Environment Doctor");
            doctor.Children.Add(new TextBlock { Text = "Check the selected toolchain, SDK, C++ build tools, debugger and editor tools.", TextWrapping = TextWrapping.Wrap });
            Button(Row(doctor), "Run diagnostics", RunDoctorAsync);
            doctor.Children.Add(report);
        }

        private void LoadEditor()
        {
            var options = SwiftSettings.Default.ReadEditor(SwiftRuntime.Workspace);
            formatSave.IsChecked = options.Format;
            lintSave.IsChecked = options.Lint;
            colorTypes.IsChecked = options.Types;
            colorVariables.IsChecked = options.Variables;
            colorFunctions.IsChecked = options.Functions;
            linterPath.Text = options.Linter ?? "";
            editorScope.SelectedIndex = options.Workspace ? 1 : 0;
            editorStatus.Text = options.Workspace ? "Using workspace overrides." : "Using global settings.";
            report.Clear();
        }

        private async Task SaveEditorAsync(bool reset, CancellationToken token)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);
            var root = SwiftRuntime.Workspace;
            var local = reset || editorScope.SelectedIndex == 1;
            if (local && root == null) throw new InvalidOperationException("Open a Swift package to change workspace settings.");
            var settings = SwiftSettings.Default;
            var previous = settings.ReadEditor(local ? root : null);
            EditorOptions options = null;
            if (!reset)
            {
                var path = linterPath.Text.Trim().Trim('"');
                if (lintSave.IsChecked == true || (path.Length != 0 && path != previous.Linter)) SwiftEditorTools.FindLinter(path);
                options = new EditorOptions
                {
                    Format = formatSave.IsChecked == true, Lint = lintSave.IsChecked == true, Types = colorTypes.IsChecked == true,
                    Functions = colorFunctions.IsChecked == true, Variables = colorVariables.IsChecked == true
                };
                settings.SaveLinter(path);
            }
            settings.SaveEditor(options, local ? root : null);
            var next = settings.ReadEditor(local ? root : null);
            SwiftPackage.Instance?.SaveEvents?.Reset();
            LoadEditor();
            if (SwiftRuntime.Restart != null && SwiftRuntime.Workspaces.Length > 0 && (previous.Types != next.Types || previous.Variables != next.Variables || previous.Functions != next.Functions))
                await SwiftPackage.RestartAsync();
        }

        private async Task RunDoctorAsync(CancellationToken token)
        {
            var root = SwiftRuntime.Workspace;
            report.Text = "Checking environment...";
            try
            {
                var result = await Task.Run(async () =>
                {
                    string bin;
                    try { bin = Toolchain.Resolve(root).BinDirectory; }
                    catch (InvalidOperationException) { bin = SwiftSettings.Default.Read(root).Path; }
                    return await SwiftDoctor.CheckAsync(bin, SwiftSettings.Default.ReadEditor(root).Linter, token);
                }, token);
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);
                report.Text = result;
            }
            catch { report.Clear(); throw; }
        }
    }
}
