using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace VSUnrealHelper
{
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid("9b2f0e4c-6a17-4d3e-8c55-1f7a2d9e0b63")]
    [ProvideAutoLoad(VSConstants.UICONTEXT.SolutionExists_string, PackageAutoLoadFlags.BackgroundLoad)]
    public sealed class VSUnrealHelperPackage : AsyncPackage, IVsRunningDocTableEvents
    {
        static readonly Guid PaneGuid = new Guid("5d8e1a3b-2c4f-4e6a-9b7d-0f1e2a3c4d5e");
        static readonly Regex ReflectionMacro = new Regex(@"\b(UCLASS|USTRUCT|UENUM|UINTERFACE|GENERATED_BODY|GENERATED_UCLASS_BODY|UPROPERTY|UFUNCTION)\s*\(", RegexOptions.Compiled);

        RunningDocumentTable Rdt;
        uint RdtCookie;
        IVsOutputWindowPane Pane;
        UhtRunner Runner;

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            var outputWindow = (IVsOutputWindow)await GetServiceAsync(typeof(SVsOutputWindow));
            Guid paneGuid = PaneGuid;
            outputWindow.CreatePane(ref paneGuid, "VSUnrealHelper", 1, 1);
            outputWindow.GetPane(ref paneGuid, out Pane);

            Runner = new UhtRunner(this);
            Rdt = new RunningDocumentTable(this);
            RdtCookie = Rdt.Advise(this);
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing && Rdt != null && RdtCookie != 0)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                Rdt.Unadvise(RdtCookie);
                RdtCookie = 0;
            }
            base.Dispose(disposing);
        }

        public int OnAfterSave(uint docCookie)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string path = Rdt.GetDocumentInfo(docCookie).Moniker;
            if(string.IsNullOrEmpty(path))
                return VSConstants.S_OK;
            if(!path.EndsWith(".h", StringComparison.OrdinalIgnoreCase))
                return VSConstants.S_OK;

            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch(IOException)
            {
                return VSConstants.S_OK;
            }
            if(!ReflectionMacro.IsMatch(text))
                return VSConstants.S_OK;

            Runner.Request(path);
            return VSConstants.S_OK;
        }

        public void Log(string line)
        {
            Pane?.OutputStringThreadSafe(line + Environment.NewLine);
        }

        public void SetStatus(string text)
        {
            JoinableTaskFactory.RunAsync(async () =>
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync(DisposalToken);
                var statusBar = (IVsStatusbar)await GetServiceAsync(typeof(SVsStatusbar));
                statusBar?.SetText(text);
            }).FileAndForget("VSUnrealHelper/SetStatus");
        }

        public bool IsSolutionBuilding()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var buildManager = (IVsSolutionBuildManager2)GetService(typeof(SVsSolutionBuildManager));
            if(buildManager == null)
                return false;
            buildManager.QueryBuildManagerBusy(out int busy);
            return busy != 0;
        }

        public int OnAfterFirstDocumentLock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining) => VSConstants.S_OK;
        public int OnBeforeLastDocumentUnlock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining) => VSConstants.S_OK;
        public int OnAfterAttributeChange(uint docCookie, uint grfAttribs) => VSConstants.S_OK;
        public int OnBeforeDocumentWindowShow(uint docCookie, int fFirstShow, IVsWindowFrame pFrame) => VSConstants.S_OK;
        public int OnAfterDocumentWindowHide(uint docCookie, IVsWindowFrame pFrame) => VSConstants.S_OK;
    }
}
