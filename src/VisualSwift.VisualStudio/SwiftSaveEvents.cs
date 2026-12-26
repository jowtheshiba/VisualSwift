using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.TextManager.Interop;
using Task = System.Threading.Tasks.Task;

namespace VisualSwift
{
    internal sealed class SwiftSaveEvents : IVsRunningDocTableEvents3, IDisposable
    {
        private readonly RunningDocumentTable documents;
        private readonly IVsEditorAdaptersFactoryService adapters;
        private readonly ErrorListProvider errors;
        private readonly uint subscription;
        private readonly Dictionary<uint, CancellationTokenSource> pending = new Dictionary<uint, CancellationTokenSource>();
        private readonly Dictionary<uint, List<ErrorTask>> issues = new Dictionary<uint, List<ErrorTask>>();
        private readonly HashSet<uint> formatting = new HashSet<uint>();
        private readonly EnvDTE.DTE dte;

        internal SwiftSaveEvents(IServiceProvider services, IComponentModel components, EnvDTE.DTE dte)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            this.dte = dte;
            adapters = components.GetService<IVsEditorAdaptersFactoryService>();
            documents = new RunningDocumentTable(services);
            errors = new ErrorListProvider(services) { ProviderName = "SwiftLint", ProviderGuid = new Guid("26024b34-5002-44eb-a13a-24ab6c638bde") };
            subscription = documents.Advise(this);
        }

        public int OnBeforeSave(uint cookie)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!formatting.Add(cookie)) return VSConstants.S_OK;
            try
            {
                var info = documents.GetDocumentInfo(cookie);
                var file = info.Moniker;
                if (file?.EndsWith(".swift", StringComparison.OrdinalIgnoreCase) != true) return VSConstants.S_OK;
                var root = SwiftWorkspace.ForUri(new Uri(file).AbsoluteUri);
                if (!SwiftSettings.Default.ReadEditor(root).Format || !(info.DocData is IVsTextBuffer native)) return VSConstants.S_OK;
                var buffer = adapters.GetDocumentBuffer(native);
                if (buffer == null || buffer.EditInProgress || !buffer.ContentType.IsOfType("swift")) return VSConstants.S_OK;
                var snapshot = buffer.CurrentSnapshot;
                var source = snapshot.GetText();
                if (string.IsNullOrWhiteSpace(source)) return VSConstants.S_OK;
                // RDT saves synchronously. Format this exact snapshot, never rewrite the saved file from disk.
                var result = ThreadHelper.JoinableTaskFactory.Run(() => Task.Run(() =>
                    SwiftEditorTools.FormatAsync(Toolchain.Resolve(root).BinDirectory, file, source, CancellationToken.None)));
                if (source == result || buffer.CurrentSnapshot != snapshot || buffer.EditInProgress) return VSConstants.S_OK;
                using (var edit = buffer.CreateEdit(EditOptions.DefaultMinimalChange, null, this))
                {
                    if (!edit.Replace(0, snapshot.Length, result) || edit.HasFailedChanges) edit.Cancel();
                    else
                    {
                        edit.Apply();
                        PrototypeLog.Write("Formatted " + Path.GetFileName(file) + " on save.");
                    }
                }
            }
            catch (Exception error) { PrototypeLog.Write("Format on save skipped. " + error.Message); }
            finally { formatting.Remove(cookie); }
            return VSConstants.S_OK;
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSSDK007", Justification = "RDT callbacks must return immediately. FileAndForget tracks the operation and Clear cancels it on close or resave.")]
        public int OnAfterSave(uint cookie)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                Clear(cookie);
                var file = documents.GetDocumentInfo(cookie).Moniker;
                if (file?.EndsWith(".swift", StringComparison.OrdinalIgnoreCase) != true) return VSConstants.S_OK;
                var root = SwiftWorkspace.ForUri(new Uri(file).AbsoluteUri);
                var options = SwiftSettings.Default.ReadEditor(root);
                if (!options.Lint) return VSConstants.S_OK;
                var cancellation = new CancellationTokenSource();
                pending[cookie] = cancellation;
                ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
                {
                    try
                    {
                        var results = await Task.Run(() => SwiftEditorTools.LintAsync(options.Linter, root, file, cancellation.Token), cancellation.Token);
                        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellation.Token);
                        cancellation.Token.ThrowIfCancellationRequested();
                        var tasks = issues[cookie] = new List<ErrorTask>();
                        foreach (var issue in results)
                        {
                            var task = new ErrorTask
                            {
                                Category = TaskCategory.BuildCompile,
                                ErrorCategory = issue.Error ? TaskErrorCategory.Error : TaskErrorCategory.Warning,
                                Document = file, Line = issue.Line, Column = issue.Column, Text = issue.Message
                            };
                            task.Navigate += Navigate;
                            tasks.Add(task);
                            errors.Tasks.Add(task);
                        }
                        PrototypeLog.Write("SwiftLint found " + results.Length + " issue(s) in " + Path.GetFileName(file));
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception error) { PrototypeLog.Write("SwiftLint failed. " + error.Message); }
                    finally
                    {
                        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                        if (pending.TryGetValue(cookie, out var current) && current == cancellation) pending.Remove(cookie);
                        cancellation.Dispose();
                    }
                }).FileAndForget("VisualSwift/SwiftLint");
            }
            catch (Exception error) { PrototypeLog.Write("SwiftLint skipped. " + error.Message); }
            return VSConstants.S_OK;
        }

        private void Navigate(object sender, EventArgs args)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!(sender is ErrorTask task) || !File.Exists(task.Document)) return;
            try
            {
                dte.ItemOperations.OpenFile(task.Document);
                if (dte.ActiveDocument?.Selection is EnvDTE.TextSelection selection)
                    selection.MoveToLineAndOffset(task.Line + 1, task.Column + 1);
            }
            catch (Exception error) { PrototypeLog.Write("SwiftLint navigation failed. " + error.Message); }
        }

        private void Clear(uint cookie)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (pending.TryGetValue(cookie, out var cancellation)) { pending.Remove(cookie); cancellation.Cancel(); }
            if (!issues.TryGetValue(cookie, out var tasks)) return;
            foreach (var task in tasks) { task.Navigate -= Navigate; errors.Tasks.Remove(task); }
            issues.Remove(cookie);
        }

        internal void Reset()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            foreach (var key in new List<uint>(pending.Keys)) Clear(key);
            foreach (var key in new List<uint>(issues.Keys)) Clear(key);
        }

        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            documents.Unadvise(subscription);
            Reset();
            errors.Dispose();
        }

        public int OnBeforeLastDocumentUnlock(uint cookie, uint flags, uint reads, uint edits)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (reads == 0 && edits == 0) Clear(cookie);
            return VSConstants.S_OK;
        }
        public int OnAfterAttributeChangeEx(uint cookie, uint attributes, IVsHierarchy oldHierarchy, uint oldItem, string oldName, IVsHierarchy newHierarchy, uint newItem, string newName)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) Clear(cookie);
            return VSConstants.S_OK;
        }
        public int OnAfterFirstDocumentLock(uint cookie, uint flags, uint reads, uint edits) => VSConstants.S_OK;
        public int OnAfterAttributeChange(uint cookie, uint attributes) => VSConstants.S_OK;
        public int OnBeforeDocumentWindowShow(uint cookie, int first, IVsWindowFrame frame) => VSConstants.S_OK;
        public int OnAfterDocumentWindowHide(uint cookie, IVsWindowFrame frame) => VSConstants.S_OK;
    }
}
