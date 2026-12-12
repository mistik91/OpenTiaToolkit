using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.Multiuser;
using OpenTiaToolkit.Core.Abstractions;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace OpenTiaToolkit.Core.Services
{
    /// <summary>
    /// Holds the currently attached TIA Portal, project, session, and PLC selection state.
    /// This is intentionally kept as a small shared context so feature services can evolve
    /// independently without duplicating ownership logic.
    /// </summary>
    internal sealed class EngineeringSessionContext
    {
        private readonly SemaphoreSlim _opennessGate = new SemaphoreSlim(1, 1);
        private readonly AsyncLocal<int> _opennessGateDepth = new AsyncLocal<int>();

        public TiaPortal? Portal { get; set; }

        public int? AttachedPortalProcessId { get; set; }

        public bool IsPortalVisible { get; set; }

        public ProjectBase? Project { get; set; }

        public LocalSession? Session { get; set; }

        public bool OwnsCurrentProject { get; set; }

        public bool OwnsCurrentSession { get; set; }

        public object? PlcSoftware { get; set; }

        public Device? CurrentPlcDevice { get; set; }

        public DeviceItem? CurrentPlcDeviceItem { get; set; }

        public string? CurrentPlcName { get; set; }

        public HmiSoftware? HmiSoftware { get; set; }

        internal HmiTagSnapshotStore TagSnapshots { get; private set; } = new();

        public string? ProjectUnavailableReason { get; private set; }

        public void ThrowIfProjectUnavailable()
        {
            if (ProjectUnavailableReason != null)
                throw new EngineeringSessionUnavailableException(ProjectUnavailableReason);
        }

        public Exception RecordReadFailure(Exception exception)
        {
            if (!EngineeringFailure.IsSessionLoss(exception)) return EngineeringFailure.Unwrap(exception);
            ProjectUnavailableReason = "TIA project/session is unavailable; recovery is required. Reset the session and explicitly reconnect/reopen the intended project. " +
                EngineeringFailure.Describe(exception);
            ClearPlcSelection();
            ClearHmiSelection();
            return new EngineeringSessionUnavailableException(ProjectUnavailableReason, exception);
        }

        public Device? CurrentHmiDevice { get; set; }

        public string? CurrentHmiName { get; set; }

        public void ClearPortalSelection()
        {
            Portal = null;
            AttachedPortalProcessId = null;
            IsPortalVisible = false;
            ClearProjectSelection();
        }

        public void ClearProjectSelection()
        {
            ProjectUnavailableReason = null;
            Project = null;
            Session = null;
            OwnsCurrentProject = false;
            OwnsCurrentSession = false;
            ClearPlcSelection();
            ClearHmiSelection();
        }

        public void ClearPlcSelection()
        {
            PlcSoftware = null;
            CurrentPlcDevice = null;
            CurrentPlcDeviceItem = null;
            CurrentPlcName = null;
        }

        public void ClearHmiSelection()
        {
            TagSnapshots = new HmiTagSnapshotStore();
            HmiSoftware = null;
            CurrentHmiDevice = null;
            CurrentHmiName = null;
        }

        public SessionResetResult ResetWithoutGate()
        {
            var hadPortal = Portal != null;
            var hadProject = Project != null || Session != null;
            var hadPlcSelection = PlcSoftware != null || CurrentPlcDevice != null || CurrentPlcDeviceItem != null || CurrentPlcName != null;
            var hadHmiSelection = HmiSoftware != null || CurrentHmiDevice != null || CurrentHmiName != null;
            string? warning = null;

            try
            {
                if (OwnsCurrentSession)
                {
                    Session?.Close();
                }
                else if (OwnsCurrentProject && Project is Project ownedProject)
                {
                    ownedProject.Close();
                }
            }
            catch (Exception ex)
            {
                warning = ex.InnerException?.Message ?? ex.Message;
            }

            try
            {
                Portal?.Dispose();
            }
            catch (Exception ex)
            {
                warning = string.IsNullOrWhiteSpace(warning)
                    ? ex.InnerException?.Message ?? ex.Message
                    : warning + " " + (ex.InnerException?.Message ?? ex.Message);
            }

            ClearPortalSelection();
            return new SessionResetResult(hadPortal, hadProject, hadPlcSelection, hadHmiSelection, warning);
        }

        public async Task RunExclusiveAsync(Func<Task> action)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            await RunExclusiveAsync(async () =>
            {
                await action().ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
        }

        public async Task<T> RunExclusiveAsync<T>(Func<Task<T>> action)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (_opennessGateDepth.Value > 0)
            {
                return await action().ConfigureAwait(false);
            }

            await _opennessGate.WaitAsync().ConfigureAwait(false);
            _opennessGateDepth.Value++;
            try
            {
                return await action().ConfigureAwait(false);
            }
            finally
            {
                _opennessGateDepth.Value--;
                _opennessGate.Release();
            }
        }

        public T RunExclusive<T>(Func<T> action)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (_opennessGateDepth.Value > 0)
            {
                return action();
            }

            _opennessGate.Wait();
            _opennessGateDepth.Value++;
            try
            {
                return action();
            }
            finally
            {
                _opennessGateDepth.Value--;
                _opennessGate.Release();
            }
        }
    }
}
