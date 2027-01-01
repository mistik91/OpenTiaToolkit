using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTiaToolkit.Application.Execution;
using OpenTiaToolkit.Contracts.Commands;
using OpenTiaToolkit.Contracts.Outcomes;
using System.Text.Json;

namespace OpenTiaToolkit.Tests.Integration
{
    [TestClass]
    [TestCategory("Integration")]
    public class WorkerProcessIntegrationTests
    {
        [DataTestMethod]
        [DataRow("true", true)]
        [DataRow("false", false)]
        [DoNotParallelize]
        public async Task Worker_DiagnosticForwarding_IsOptInAndSeparateFromIpc(string setting, bool expectedForwarding)
        {
            TextWriter original = Console.Error;
            var captured = new StringWriter();
            try
            {
                Console.SetError(captured);
                using (WorkerProcessTransport transport = await WorkerProcessTransport.StartAsync(
                    ResolveWorkerPath(), TimeSpan.FromSeconds(20), CancellationToken.None,
                    new Dictionary<string, string> { ["OPEN_TIA_WORKER_FORWARD_STDERR"] = setting }))
                {
                    // Input validation returns before any TIA call and emits a worker log.
                    var outcome = await transport.ExecuteAsync(new CommandInvocation
                    {
                        CommandName = "export-block"
                    }, CancellationToken.None);
                    Assert.IsFalse(outcome.Success);
                    StringAssert.Contains(outcome.Message, "Missing required parameter: plc-name");
                }
            }
            finally { Console.SetError(original); }
            if (expectedForwarding) StringAssert.Contains(captured.ToString(), "Executing command: export-block");
            else Assert.AreEqual(string.Empty, captured.ToString());
        }

        [TestMethod]
        public async Task Worker_TagCheckpointCanCancelAndDrainBeforeAnotherCommand()
        {
            using var transport = await WorkerProcessTransport.StartAsync(ResolveWorkerPath(), TimeSpan.FromSeconds(30), CancellationToken.None);
            using var cancel = new CancellationTokenSource();
            var reports = new List<int>();
            var invocation = new CommandInvocation
            {
                CommandName = "list-hmi-tags",
                Arguments = new Dictionary<string, JsonElement>
                {
                    ["hmi-name"] = JsonSerializer.SerializeToElement("NoProject"),
                    ["root-path"] = JsonSerializer.SerializeToElement("Signal")
                },
                ReportTagProgress = progress =>
                {
                    reports.Add(progress.Scanned);
                    cancel.Cancel();
                    return Task.CompletedTask;
                }
            };
            var result = await transport.ExecuteAsync(invocation, cancel.Token);
            CollectionAssert.AreEqual(new[] { 0 }, reports);
            Assert.AreEqual(ErrorCode.Cancelled, result.Error!.Code);
            Assert.AreEqual(invocation.CorrelationId, result.CorrelationId);
            var next = new CommandInvocation { CommandName = "version" };
            var version = await transport.ExecuteAsync(next, CancellationToken.None);
            Assert.IsTrue(version.Success, version.Message);
            Assert.AreEqual(next.CorrelationId, version.CorrelationId);
        }

        [TestMethod]
        public async Task Worker_HealthAndCatalog_RoundTripAcrossProcessBoundary()
        {
            string workerPath = ResolveWorkerPath();

            using (WorkerProcessTransport transport = await WorkerProcessTransport.StartAsync(
                workerPath,
                TimeSpan.FromSeconds(20),
                CancellationToken.None))
            {
                CommandDescriptor[] commands = await transport.GetCommandsAsync(CancellationToken.None);

                Assert.IsTrue(commands.Length >= 124, $"Expected the shared command catalog, got {commands.Length} commands.");
                Assert.AreEqual(commands.Length, commands.Select(command => command.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
                Assert.IsTrue(commands.Any(command => command.Name == "list-instances" && command.Risk == CommandRisk.ReadOnly));
                Assert.IsTrue(commands.Any(command => command.Name == "modify-tags" && command.Risk == CommandRisk.Mutating));
                Assert.IsTrue(commands.Any(command => command.Name == "delete-blocks" && command.Risk == CommandRisk.Destructive));
            }
        }

        [TestMethod]
        public async Task Worker_V21ValidationCommandsAdvertiseTheReadOnlyContractAndRequireTheNativeApi()
        {
            using var transport = await WorkerProcessTransport.StartAsync(
                ResolveWorkerPath(), TimeSpan.FromSeconds(20), CancellationToken.None);
            var commands = await transport.GetCommandsAsync(CancellationToken.None);
            var project = commands.Single(command => command.Name == "validate-project");
            var tags = commands.Single(command => command.Name == "validate-plc-tags");
            Assert.AreEqual(CommandRisk.ReadOnly, project.Risk);
            Assert.AreEqual(CommandRisk.ReadOnly, tags.Risk);
            CollectionAssert.AreEquivalent(new[] { "expected-project-path" },
                project.Parameters.Select(parameter => parameter.Name).ToArray());
            Assert.IsTrue(tags.EnforcesResolvedFilePolicy);
            Assert.AreEqual(CommandParameterKind.Path, tags.Parameters.Single(parameter => parameter.Name == "output-path").Kind);

            var capabilities = await transport.ExecuteAsync(new CommandInvocation { CommandName = "capabilities" }, CancellationToken.None);
            Assert.IsTrue(capabilities.Success, capabilities.Message);
            var validation = capabilities.Data!.Value.GetProperty("validation");
            Assert.IsFalse(validation.GetProperty("project").GetProperty("available").GetBoolean());
            Assert.IsFalse(validation.GetProperty("plcTags").GetProperty("available").GetBoolean());
            foreach (var name in new[] { project.Name, tags.Name })
            {
                var result = await transport.ExecuteAsync(new CommandInvocation { CommandName = name }, CancellationToken.None);
                Assert.IsFalse(result.Success);
                Assert.IsFalse(result.Data!.Value.GetProperty("available").GetBoolean());
                StringAssert.Contains(result.Message, "native V21.1 worker");
            }
        }

        [TestMethod]
        public async Task Worker_DeviceCompileRequiresConfirmationAndAnExactTarget()
        {
            using var transport = await WorkerProcessTransport.StartAsync(
                ResolveWorkerPath(), TimeSpan.FromSeconds(20), CancellationToken.None);
            var commands = await transport.GetCommandsAsync(CancellationToken.None);
            var command = commands.Single(c => c.Name == "compile-device");
            Assert.AreEqual(CommandRisk.Mutating, command.Risk);
            Assert.IsFalse(command.SupportsPreview);
            CollectionAssert.AreEquivalent(new[] { "expected-project-path", "device-name", "confirm" },
                command.Parameters.Select(p => p.Name).ToArray());
            // Call the worker directly so host mutation policy cannot mask a missing worker guard.
            var args = new Dictionary<string, JsonElement>
            {
                ["device-name"] = JsonSerializer.SerializeToElement("HandPLC"),
                ["expected-project-path"] = JsonSerializer.SerializeToElement(@"C:\Engineering\Empty\Empty.ap21_1")
            };
            async Task Reject(string reason)
            {
                var outcome = await transport.ExecuteAsync(new CommandInvocation
                {
                    CommandName = command.Name,
                    Arguments = args
                }, CancellationToken.None);
                Assert.IsFalse(outcome.Success);
                Assert.AreEqual(ErrorCode.ValidationFailed, outcome.Error?.Code);
                StringAssert.Contains(outcome.Message, reason);
                Assert.IsFalse(outcome.Data!.Value.GetProperty("compilePerformed").GetBoolean());
            }

            await Reject("confirm=true");
            args["confirm"] = JsonSerializer.SerializeToElement(false);
            await Reject("confirm=true");
            args["confirm"] = JsonSerializer.SerializeToElement(true);
            args["dry-run"] = JsonSerializer.SerializeToElement(true);
            await Reject("no dry run");
            args.Remove("dry-run");
            await Reject("standalone project");
        }

        [DataTestMethod]
        [DataRow("export-plc-alarm-text-list", "plcAlarmTextDocuments", false, "output-path")]
        [DataRow("import-plc-alarm-text-list", "plcAlarmTextDocuments", true, "input-path")]
        [DataRow("export-hardware-declaration", "hardwareDeclarationExport", false, "output-path")]
        [DataRow("import-hardware-declaration", "hardwareDeclarationImport", true, "source-path")]
        [DataRow("import-and-provision-plc", "hardwareDeclarationImport", true, "source-path")]
        [DataRow("export-library-texts", "libraryTextExchange", false, "output-path")]
        [DataRow("import-library-texts", "libraryTextExchange", true, "input-path")]
        public async Task Worker_V21DocumentCommandsAdvertiseResolvedPathsAndRequireTheNativeApi(
            string name, string capability, bool import, string artifactParameter)
        {
            using var transport = await WorkerProcessTransport.StartAsync(
                ResolveWorkerPath(), TimeSpan.FromSeconds(20), CancellationToken.None);
            var commands = await transport.GetCommandsAsync(CancellationToken.None);
            var command = commands.Single(item => item.Name == name);
            Assert.AreEqual(import ? CommandRisk.Mutating : CommandRisk.ReadOnly, command.Risk);
            Assert.AreEqual(import, command.SupportsPreview);
            Assert.IsTrue(command.EnforcesResolvedFilePolicy);
            Assert.AreEqual(CommandParameterKind.Path, command.Parameters.Single(parameter => parameter.Name == artifactParameter).Kind);
            if (name == "import-library-texts")
                Assert.AreEqual(CommandParameterKind.Path, command.Parameters.Single(parameter => parameter.Name == "manifest-path").Kind);

            var capabilities = await transport.ExecuteAsync(new CommandInvocation { CommandName = "capabilities" }, CancellationToken.None);
            Assert.IsTrue(capabilities.Success, capabilities.Message);
            Assert.IsFalse(capabilities.Data!.Value.GetProperty(capability).GetProperty("available").GetBoolean());

            var result = await transport.ExecuteAsync(new CommandInvocation { CommandName = name }, CancellationToken.None);
            Assert.IsFalse(result.Success);
            Assert.IsFalse(result.Data!.Value.GetProperty("available").GetBoolean());
            StringAssert.Contains(result.Message, "native V21.1 worker");
        }

        [TestMethod]
        public async Task Worker_DiagnosticsUseLegacyOverrideToReadV21CompatibilityApiFromV211()
        {
            string portalRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Siemens", "Automation", "Portal V21.1");
            string apiDirectory = Path.Combine(portalRoot, "PublicAPI", "V21", "net48");
            string baseAssembly = Path.Combine(apiDirectory, "Siemens.Engineering.Base.dll");
            if (!File.Exists(baseAssembly))
                Assert.Inconclusive("This check requires a standard V21.1 install with the V21 compatibility API.");

            using var transport = await WorkerProcessTransport.StartAsync(
                ResolveWorkerPath(), TimeSpan.FromSeconds(20), CancellationToken.None,
                new Dictionary<string, string> { ["OPEN_TIA_PORTAL_ROOT"] = "", ["TiaPortalLocation"] = portalRoot });

            var doctor = await transport.ExecuteAsync(new CommandInvocation { CommandName = "doctor" }, CancellationToken.None);
            JsonElement diagnostics = doctor.Data!.Value;
            Assert.AreEqual(portalRoot, diagnostics.GetProperty("portalRoot").GetString());
            Assert.AreEqual(apiDirectory, diagnostics.GetProperty("opennessApiDirectory").GetString());
            Assert.AreEqual("21.0.0.0", diagnostics.GetProperty("opennessAssemblyVersion").GetString());
            Assert.AreEqual(File.Exists(Path.Combine(apiDirectory, "Siemens.Engineering.Startdrive.dll")),
                diagnostics.GetProperty("startdrive").GetProperty("available").GetBoolean());

            var describe = await transport.ExecuteAsync(new CommandInvocation { CommandName = "describe-api" }, CancellationToken.None);
            Assert.IsTrue(describe.Success);
            var api = describe.Data!.Value.GetProperty("Assemblies").EnumerateArray()
                .Single(assembly => assembly.GetProperty("Name").GetString() == "Siemens.Engineering.Base.dll");
            Assert.AreEqual(diagnostics.GetProperty("siemensAssemblies").GetProperty("Siemens.Engineering.Base.dll").GetString(),
                api.GetProperty("Sha256").GetString());
        }

        [TestMethod]
        public async Task Worker_InjectedCrash_IsObservedAsUnavailableWithoutCrashingHost()
        {
            string workerPath = ResolveWorkerPath();
            using (WorkerProcessTransport transport = await WorkerProcessTransport.StartAsync(
                workerPath,
                TimeSpan.FromSeconds(20),
                CancellationToken.None,
                new Dictionary<string, string> { ["OPEN_TIA_WORKER_FAILURE_INJECTION"] = "crash:before-execute" }))
            {
                await Assert.ThrowsExceptionAsync<EndOfStreamException>(() => transport.ExecuteAsync(
                    new CommandInvocation { CommandName = "list-instances" },
                    CancellationToken.None));
            }
        }

        [TestMethod]
        public async Task Worker_BlueprintPlanAndApply_UsesOneTimeStateBoundToken()
        {
            string blueprintPath = Path.Combine(Path.GetTempPath(), "opentia-blueprint-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(blueprintPath, "{\"schemaVersion\":\"1.0\",\"name\":\"disconnect\",\"requiredWorker\":\"V21\",\"steps\":[{\"id\":\"disconnect\",\"command\":\"disconnect-portal\",\"arguments\":{}}]}");
            try
            {
                using (ToolkitSession transport = await ToolkitSession.StartAsync(
                    ResolveWorkerPath(),
                    Path.Combine(Path.GetTempPath(), "opentia-blueprint-audit-" + Guid.NewGuid().ToString("N") + ".jsonl"),
                    CancellationToken.None))
                {
                    var plan = await transport.ExecuteAsync(new CommandInvocation
                    {
                        CommandName = "plan-blueprint",
                        Arguments = new Dictionary<string, JsonElement> { ["blueprint-path"] = JsonSerializer.SerializeToElement(blueprintPath) }
                    }, CancellationToken.None);
                    Assert.IsTrue(plan.Success, plan.Message);
                    string token = plan.Data!.Value.GetProperty("ApplyToken").GetString()!;
                    var denied = await transport.ExecuteAsync(new CommandInvocation
                    {
                        CommandName = "apply-blueprint",
                        Arguments = new Dictionary<string, JsonElement> { ["apply-token"] = JsonSerializer.SerializeToElement(token) }
                    }, CancellationToken.None);
                    Assert.IsFalse(denied.Success);
                    Assert.AreEqual("PolicyDenied", denied.Error!.Code.ToString());
                    var apply = await transport.ExecuteAsync(new CommandInvocation
                    {
                        CommandName = "apply-blueprint",
                        Arguments = new Dictionary<string, JsonElement>
                        {
                            ["apply-token"] = JsonSerializer.SerializeToElement(token),
                            ["confirm"] = JsonSerializer.SerializeToElement(true)
                        }
                    }, CancellationToken.None);
                    Assert.IsTrue(apply.Success, apply.Message);
                    var replay = await transport.ExecuteAsync(new CommandInvocation
                    {
                        CommandName = "apply-blueprint",
                        Arguments = new Dictionary<string, JsonElement>
                        {
                            ["apply-token"] = JsonSerializer.SerializeToElement(token),
                            ["confirm"] = JsonSerializer.SerializeToElement(true)
                        }
                    }, CancellationToken.None);
                    Assert.IsFalse(replay.Success);
                    StringAssert.Contains(replay.Message, "already consumed");
                }
            }
            finally { File.Delete(blueprintPath); }
        }

        [TestMethod]
        public async Task Worker_ApiDescriptionMatchesCommittedMigrationProfile()
        {
            using (WorkerProcessTransport transport = await WorkerProcessTransport.StartAsync(ResolveWorkerPath(), TimeSpan.FromSeconds(30), CancellationToken.None))
            {
                var describe = await transport.ExecuteAsync(new CommandInvocation { CommandName = "describe-api" }, CancellationToken.None);
                Assert.IsTrue(describe.Success, describe.Message);
                Assert.AreEqual("V21", describe.Data!.Value.GetProperty("TiaVersion").GetString());
                var diff = await transport.ExecuteAsync(new CommandInvocation { CommandName = "diff-api-profile" }, CancellationToken.None);
                Assert.IsTrue(diff.Success, diff.Message);
                Assert.IsTrue(diff.Data!.Value.GetProperty("Compatible").GetBoolean());
            }
        }

        [DataTestMethod]
        [DataRow("compare-hardware-declaration")]
        [DataRow("analyze-hardware-compatibility")]
        public async Task Worker_OfflineAnalysisEnforcesPolicyOnEachPackage(string name)
        {
            var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "hwd-" + Guid.NewGuid().ToString("N")));
            try
            {
                const string yaml = "Devices: [{Name: PLC, Modules: [{Name: CPU, Slot: 1, TypeIdentifier: {OrderNumber: X, Version: V1}}]}]";
                var path = Path.Combine(directory.FullName, "PLC.yml");
                File.WriteAllText(path, yaml);
                using var worker = await WorkerProcessTransport.StartAsync(ResolveWorkerPath(), TimeSpan.FromSeconds(30), CancellationToken.None);
                var command = (await worker.GetCommandsAsync(CancellationToken.None)).Single(c => c.Name == name);
                Assert.AreEqual(CommandRisk.ReadOnly, command.Risk);
                Assert.IsTrue(command.EnforcesResolvedFilePolicy);
                Assert.IsTrue(command.Parameters.All(p => p.Kind == CommandParameterKind.Path && p.Required));
                var args = new Dictionary<string, JsonElement> { ["source-path"] = JsonSerializer.SerializeToElement(path) };
                if (name == "compare-hardware-declaration")
                {
                    path = Path.Combine(directory.FullName, "Candidate.hwl.yml");
                    File.WriteAllText(path, yaml);
                    args["comparison-path"] = JsonSerializer.SerializeToElement(path);
                }
                var invocation = new CommandInvocation
                {
                    CommandName = name,
                    Arguments = args,
                    FilePolicy = new CommandFilePolicy { AllowedRoots = new[] { directory.FullName }, MaxInputFileBytes = 128 }
                };
                var result = await worker.ExecuteAsync(invocation, CancellationToken.None);
                Assert.IsTrue(result.Success, result.Message);
                Assert.IsFalse(result.Data!.Value.GetProperty("nativeValidationPerformed").GetBoolean());
                foreach (var suffix in new[] { ".tia.lock.json", ".opentia.json", ".yml" })
                {
                    var deniedPath = Path.ChangeExtension(path, suffix);
                    File.WriteAllText(deniedPath, new string('x', 129));
                    var denied = await worker.ExecuteAsync(invocation, CancellationToken.None);
                    Assert.IsFalse(denied.Success);
                    Assert.AreEqual(ErrorCode.PolicyDenied, denied.Error!.Code, denied.Message);
                    File.Delete(deniedPath);
                }
            }
            finally { directory.Delete(recursive: true); }
        }

        [TestMethod]
        public async Task Worker_InspectsOfflineAndEnforcesPolicyOnHardwareCompanionsAndGsdml()
        {
            var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "opentia-hwd-" + Guid.NewGuid().ToString("N")));
            try
            {
                var path = Path.Combine(directory.FullName, "Station.hwl.yml");
                File.WriteAllText(path, "Devices: [{Name: PLC, Modules: [{Name: CPU, Slot: 1, TypeIdentifier: {OrderNumber: X}}]}]");
                using var worker = await WorkerProcessTransport.StartAsync(ResolveWorkerPath(), TimeSpan.FromSeconds(30), CancellationToken.None);
                CommandInvocation Inspect() => new()
                {
                    CommandName = "inspect-hardware-declaration",
                    Arguments = new Dictionary<string, JsonElement> { ["source-path"] = JsonSerializer.SerializeToElement(path) },
                    FilePolicy = new CommandFilePolicy { AllowedRoots = new[] { directory.FullName }, MaxInputFileBytes = 128 }
                };
                foreach (var suffix in new[] { ".tia.lock.json", ".opentia.json" })
                {
                    var companion = Path.ChangeExtension(path, suffix);
                    File.WriteAllText(companion, new string('x', 129));
                    var denied = await worker.ExecuteAsync(Inspect(), CancellationToken.None);
                    Assert.IsFalse(denied.Success);
                    Assert.AreEqual(ErrorCode.PolicyDenied, denied.Error!.Code, denied.Message);
                    File.WriteAllText(companion, "{bad");
                    var invalid = await worker.ExecuteAsync(Inspect(), CancellationToken.None);
                    Assert.IsFalse(invalid.Success);
                    Assert.AreEqual(ErrorCode.ValidationFailed, invalid.Error!.Code, invalid.Message);
                    Assert.IsFalse(invalid.Data!.Value.GetProperty("valid").GetBoolean());
                    File.Delete(companion);
                }
                var result = await worker.ExecuteAsync(Inspect(), CancellationToken.None);
                Assert.IsTrue(result.Success, result.Message);
                Assert.IsFalse(result.Data!.Value.GetProperty("nativeValidationPerformed").GetBoolean());
                Assert.IsFalse(result.Data.Value.TryGetProperty("gsdmlAnalysis", out _));

                var xml = Path.Combine(directory.FullName, "vendor.xml");
                File.WriteAllText(xml, new string('x', 129));
                var comparison = Inspect();
                comparison.Arguments = new Dictionary<string, JsonElement>
                {
                    ["source-path"] = JsonSerializer.SerializeToElement(path),
                    ["gsdml-path"] = JsonSerializer.SerializeToElement(xml)
                };
                var oversized = await worker.ExecuteAsync(comparison, CancellationToken.None);
                Assert.IsFalse(oversized.Success);
                Assert.AreEqual(ErrorCode.PolicyDenied, oversized.Error!.Code, oversized.Message);
            }
            finally { directory.Delete(recursive: true); }
        }

        [TestMethod]
        public async Task Worker_HardwareStructuralValidation_BlocksBeforeTiaWithValidationOutcome()
        {
            var operations = new object[]
            {
                new { op = "create-device-with-item", resultId = "station", typeIdentifier = "OrderNumber:IM", deviceName = "Station", itemName = "Station" },
                new { op = "plug-item", resultId = "inputs", targetRef = "station", typeIdentifier = "OrderNumber:DI", itemName = "Inputs", positionNumber = 2 },
                new { op = "set-io-address-start", targetRef = "station", target = new { itemPath = new[] { "Inputs", "Inputs" } }, addressIndex = 0, startAddress = 96 },
                new { op = "connect-node-to-subnet", targetRef = "station", target = new { itemPath = new[] { "Station", "PROFINET interface" } }, subnetName = "PN" }
            };
            using (WorkerProcessTransport transport = await WorkerProcessTransport.StartAsync(
                ResolveWorkerPath(), TimeSpan.FromSeconds(20), CancellationToken.None))
            {
                var outcome = await transport.ExecuteAsync(new CommandInvocation
                {
                    CommandName = "apply-hardware-patch",
                    Arguments = new Dictionary<string, JsonElement>
                    {
                        ["operations"] = JsonSerializer.SerializeToElement(operations)
                    }
                }, CancellationToken.None);

                Assert.IsFalse(outcome.Success);
                Assert.AreEqual(ErrorCode.ValidationFailed, outcome.Error!.Code);
                Assert.IsTrue(outcome.Data!.Value.GetProperty("ValidationBlocked").GetBoolean());
                Assert.IsFalse(outcome.Data.Value.GetProperty("RolledBack").GetBoolean());
                Assert.AreEqual(3, outcome.Data.Value.GetProperty("ValidationIssues").GetArrayLength());
            }
        }

        private static string ResolveWorkerPath()
        {
            string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ?? "Debug";
            return Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                "..", "..", "..", "..", "..",
                "src", "OpenTiaToolkit.Worker.V21", "bin", configuration, "net48",
                "OpenTiaToolkit.Worker.V21.exe"));
        }
    }
}
