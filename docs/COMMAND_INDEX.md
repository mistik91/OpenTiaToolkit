# Command index

Choose a task, then expand its row. Open a command to see its parameters and defaults. The 24 groups below cover **218 commands shared by the CLI and MCP** and **3 MCP-only session tools**.

[PLC hardware and programming](#plc-hardware-and-programming) · [WinCC Unified](#wincc-unified-engineering) · [Projects and team workflows](#tia-projects-and-team-workflows) · [Examples](#examples)

**Search offline.** Download the raw [source HTML index](assets/command-index-preview.15.html) and open it locally. The earlier preview.15 installer candidate includes 215 shared commands and predates PLC provisioning and both offline analysis commands. Try `LAD`, `trend logging` or `audit-hardware-tag-mappings`. You can search and see required arguments offline. Links to the full reference need an internet connection.

**Before changing a project**, check the [Portal version and installed components](TIA_PORTAL_VERSION_SUPPORT.md) and confirm the target. Start with a project copy, preview changes where supported and read back the result. Each group lists related commands. Run only the ones your task requires.

## PLC hardware and programming

<details>
<summary><strong>PLC hardware configuration</strong> · Check module compatibility and plan rack or AutomationML changes.</summary>

[Hardware configuration](HARDWARE_AUTOMATION.md) · [AutomationML additions and limits](AUTOMATIONML.md)

- **Inspect a station** · [`get-hardware-tree`](generated/COMMAND_REFERENCE.md#get-hardware-tree) · [`get-device-info`](generated/COMMAND_REFERENCE.md#get-device-info) · [`get-device-item-info`](generated/COMMAND_REFERENCE.md#get-device-item-info) · [`get-hardware-item-capabilities`](generated/COMMAND_REFERENCE.md#get-hardware-item-capabilities) · [`get-hardware-feature-attributes`](generated/COMMAND_REFERENCE.md#get-hardware-feature-attributes)
- **Check a slot** · [`find-hardware-catalog-items`](generated/COMMAND_REFERENCE.md#find-hardware-catalog-items) · [`find-hardware-module-types`](generated/COMMAND_REFERENCE.md#find-hardware-module-types) · [`can-plug-hardware-item`](generated/COMMAND_REFERENCE.md#can-plug-hardware-item)
- **Configure hardware** · [`add-device`](generated/COMMAND_REFERENCE.md#add-device) · [`apply-hardware-patch`](generated/COMMAND_REFERENCE.md#apply-hardware-patch) · [Reconstruct a new GSD station layout](HARDWARE_AUTOMATION.md#gsd-station-reconstruction)
- **Import and provision a new CPU 1511-1 PN** · [`import-and-provision-plc`](generated/COMMAND_REFERENCE.md#import-and-provision-plc) · [Credential setup and limits](HARDWARE_AUTOMATION.md#import-and-provision-a-new-plc) (source build after preview.15 qualification)
- **Compare hardware and assess compatibility** · [`compare-hardware-declaration`](generated/COMMAND_REFERENCE.md#compare-hardware-declaration) · [`analyze-hardware-compatibility`](generated/COMMAND_REFERENCE.md#analyze-hardware-compatibility) · [Read the reports](HARDWARE_AUTOMATION.md#compare-hardware-declarations-offline)
- **Inspect hardware declarations offline** · [`inspect-hardware-declaration`](generated/COMMAND_REFERENCE.md#inspect-hardware-declaration) with [ET 200SP](HARDWARE_AUTOMATION.md#et-200sp-distributed-io), [ET 200MP and module variants](HARDWARE_AUTOMATION.md#et-200mp-and-module-variants) and [dual PROFINET](HARDWARE_AUTOMATION.md#multiple-profinet-interfaces) examples · [Safety and protection checks](HARDWARE_AUTOMATION.md#failsafe-declarations-and-protected-configurations) and optional [GSDML slot comparison](HARDWARE_AUTOMATION.md#compare-gsdml-slots-offline) (either worker)
- **Preview, import or extend hardware from a declaration** · [`import-hardware-declaration`](generated/COMMAND_REFERENCE.md#import-hardware-declaration) (native V21.1) · [Add a network](HARDWARE_AUTOMATION.md#independent-additions) · [Add a station](HARDWARE_AUTOMATION.md#add-stations-to-an-existing-io-system) · [Append modules](HARDWARE_AUTOMATION.md#append-modules-to-an-existing-et-200mp)
- **Export hardware declaration data** · [`export-hardware-declaration`](generated/COMMAND_REFERENCE.md#export-hardware-declaration) (native V21.1) · [Startdrive and SINAMICS coverage](HARDWARE_AUTOMATION.md#startdrive-and-sinamics-coverage)
- **Compile one station** · [`compile-device`](generated/COMMAND_REFERENCE.md#compile-device) (includes hardware)
- **Compare or apply AutomationML** · [`inspect-automationml`](generated/COMMAND_REFERENCE.md#inspect-automationml) · [`apply-automationml`](generated/COMMAND_REFERENCE.md#apply-automationml)

</details>

<details>
<summary><strong>PROFINET and drives</strong> · Inspect network interfaces, GSD parameters and Startdrive telegrams.</summary>

Use the [hardware patch workflow](HARDWARE_AUTOMATION.md) for supported PROFINET configuration changes.

- **Network and device data** · [`get-hardware-networks`](generated/COMMAND_REFERENCE.md#get-hardware-networks) · [`get-hardware-network-item-attributes`](generated/COMMAND_REFERENCE.md#get-hardware-network-item-attributes) · [`get-gsd-parameter-data`](generated/COMMAND_REFERENCE.md#get-gsd-parameter-data)
- **Drives** · [`get-hardware-drive-telegrams`](generated/COMMAND_REFERENCE.md#get-hardware-drive-telegrams) · [`get-hardware-drive-parameters`](generated/COMMAND_REFERENCE.md#get-hardware-drive-parameters)

</details>

<details>
<summary><strong>I/O addresses and PLC tags</strong> · Find tags outside configured I/O ranges and review renames.</summary>

[PLC tag validation](PROJECT_AND_PLC_TAG_VALIDATION.md) requires the native V21.1 worker.

- **Compare addresses** · [`get-hardware-io-addresses`](generated/COMMAND_REFERENCE.md#get-hardware-io-addresses) · [`audit-hardware-tag-mappings`](generated/COMMAND_REFERENCE.md#audit-hardware-tag-mappings) · [`export-tags`](generated/COMMAND_REFERENCE.md#export-tags) · [`validate-plc-tags`](generated/COMMAND_REFERENCE.md#validate-plc-tags)
- **Edit tags and fields** · [`modify-tags`](generated/COMMAND_REFERENCE.md#modify-tags) · [`find-replace-tags`](generated/COMMAND_REFERENCE.md#find-replace-tags) · [`find-replace-db-members`](generated/COMMAND_REFERENCE.md#find-replace-db-members) · [`find-replace-udt-members`](generated/COMMAND_REFERENCE.md#find-replace-udt-members)

</details>

<details>
<summary><strong>PLC diagnostics</strong> · Inspect watch tables, technology objects and online status.</summary>

- **Inspect offline objects** · [`list-watch-tables`](generated/COMMAND_REFERENCE.md#list-watch-tables) · [`get-watch-table-details`](generated/COMMAND_REFERENCE.md#get-watch-table-details) · [`list-technology-objects`](generated/COMMAND_REFERENCE.md#list-technology-objects) · [`get-technology-object-details`](generated/COMMAND_REFERENCE.md#get-technology-object-details)
- **Check online state** · [`get-online-status`](generated/COMMAND_REFERENCE.md#get-online-status) · [`compare-software`](generated/COMMAND_REFERENCE.md#compare-software)
- **Change CPU state** · [`start-cpu`](generated/COMMAND_REFERENCE.md#start-cpu) · [`stop-cpu`](generated/COMMAND_REFERENCE.md#stop-cpu)

</details>

<details>
<summary><strong>PLC import and export</strong> · Exchange blocks, data types, source files and SIMATIC SD documents.</summary>

For agent-authored code, follow the [PLC transaction workflow](CLI_USAGE.md#persistent-multi-block-plc-code-transactions).

- **Export PLC or block XML** · [`export-plc`](generated/COMMAND_REFERENCE.md#export-plc) · [`export-block`](generated/COMMAND_REFERENCE.md#export-block)
- **Import block XML** · [`import-block`](generated/COMMAND_REFERENCE.md#import-block) · [`import-blocks`](generated/COMMAND_REFERENCE.md#import-blocks)
- **Exchange PLC types** · [`export-type`](generated/COMMAND_REFERENCE.md#export-type) · [`export-types`](generated/COMMAND_REFERENCE.md#export-types) · [`import-type`](generated/COMMAND_REFERENCE.md#import-type) · [`import-types`](generated/COMMAND_REFERENCE.md#import-types)
- **Work with external sources** · [`list-external-sources`](generated/COMMAND_REFERENCE.md#list-external-sources) · [`export-block-as-source`](generated/COMMAND_REFERENCE.md#export-block-as-source) · [`import-source`](generated/COMMAND_REFERENCE.md#import-source) · [`delete-external-source`](generated/COMMAND_REFERENCE.md#delete-external-source)
- **Export and validate documents** · [`export-block-as-docs`](generated/COMMAND_REFERENCE.md#export-block-as-docs) · [`export-blocks-as-docs`](generated/COMMAND_REFERENCE.md#export-blocks-as-docs) · [`validate-plc-documents`](generated/COMMAND_REFERENCE.md#validate-plc-documents)
- **Plan and apply a document import** · [`plan-block-document-import`](generated/COMMAND_REFERENCE.md#plan-block-document-import) · [`apply-block-document-import`](generated/COMMAND_REFERENCE.md#apply-block-document-import)
- **Import documents directly** · [`import-block-from-docs`](generated/COMMAND_REFERENCE.md#import-block-from-docs) · [`import-blocks-from-docs`](generated/COMMAND_REFERENCE.md#import-blocks-from-docs)

</details>

<details>
<summary><strong>LAD and SCL editing</strong> · Check which formats the target supports before editing a block.</summary>

Use [PLC code discovery](../skills/plc-code-engineering/SKILL.md) to choose a supported route. LAD changes can use SIMATIC SD documents. Native SCL uses source files.

- **Discover and validate** · [`discover-plc-code-capabilities`](generated/COMMAND_REFERENCE.md#discover-plc-code-capabilities) · [`describe-plc-code-formats`](generated/COMMAND_REFERENCE.md#describe-plc-code-formats) · [`validate-plc-code-artifact`](generated/COMMAND_REFERENCE.md#validate-plc-code-artifact)
- **Add SIMATIC SD (S7DCL), SCL or SimaticML changes to a transaction** · [`add-plc-code-transaction-operation`](generated/COMMAND_REFERENCE.md#add-plc-code-transaction-operation) · [`add-scl-source-transaction-operation`](generated/COMMAND_REFERENCE.md#add-scl-source-transaction-operation) · [`add-simaticml-transaction-operation`](generated/COMMAND_REFERENCE.md#add-simaticml-transaction-operation)
- **Generate or manage blocks** · [`generate-blocks-from-source`](generated/COMMAND_REFERENCE.md#generate-blocks-from-source) · [`create-block`](generated/COMMAND_REFERENCE.md#create-block) · [`delete-blocks`](generated/COMMAND_REFERENCE.md#delete-blocks)

</details>

<details>
<summary><strong>Cross-references and compilation</strong> · Trace affected code, review a transaction and compile PLC software.</summary>

[Transaction and recovery guidance](CLI_USAGE.md#persistent-multi-block-plc-code-transactions) explains when changes persist and when recovery restores baselines.

- **Select a PLC** · [`list-plcs`](generated/COMMAND_REFERENCE.md#list-plcs) · [`open-plc`](generated/COMMAND_REFERENCE.md#open-plc) · [`get-software-tree`](generated/COMMAND_REFERENCE.md#get-software-tree)
- **Find blocks and references** · [`get-blocks`](generated/COMMAND_REFERENCE.md#get-blocks) · [`search-blocks`](generated/COMMAND_REFERENCE.md#search-blocks) · [`get-block-info`](generated/COMMAND_REFERENCE.md#get-block-info) · [`get-cross-references`](generated/COMMAND_REFERENCE.md#get-cross-references)
- **Inspect qualification evidence** · [`list-plc-code-evidence`](generated/COMMAND_REFERENCE.md#list-plc-code-evidence) · [`query-plc-code-evidence`](generated/COMMAND_REFERENCE.md#query-plc-code-evidence) · [`get-plc-code-evidence`](generated/COMMAND_REFERENCE.md#get-plc-code-evidence)
- **Start a transaction** · [`begin-plc-code-transaction`](generated/COMMAND_REFERENCE.md#begin-plc-code-transaction) · [`begin-promoted-plc-code-transaction`](generated/COMMAND_REFERENCE.md#begin-promoted-plc-code-transaction)
- **Review impact** · [`plan-plc-code-transaction`](generated/COMMAND_REFERENCE.md#plan-plc-code-transaction) · [`get-plc-code-impact`](generated/COMMAND_REFERENCE.md#get-plc-code-impact) · [`approve-plc-code-impact`](generated/COMMAND_REFERENCE.md#approve-plc-code-impact)
- **Apply and compile** · [`apply-plc-code-transaction`](generated/COMMAND_REFERENCE.md#apply-plc-code-transaction) · [`compile-software`](generated/COMMAND_REFERENCE.md#compile-software)
- **Inspect the journal** · [`list-plc-code-transactions`](generated/COMMAND_REFERENCE.md#list-plc-code-transactions) · [`get-plc-code-transaction`](generated/COMMAND_REFERENCE.md#get-plc-code-transaction)
- **Discard or recover a transaction** · [`discard-plc-code-transaction`](generated/COMMAND_REFERENCE.md#discard-plc-code-transaction) · [`recover-plc-code-transaction`](generated/COMMAND_REFERENCE.md#recover-plc-code-transaction)
- **Add a type deletion** · [`add-delete-plc-type-transaction-operation`](generated/COMMAND_REFERENCE.md#add-delete-plc-type-transaction-operation)

</details>

<details>
<summary><strong>PLCSIM Advanced testing</strong> · Check a test vector and run a disposable PLC behavior test.</summary>

[Behavioral verification](CLI_USAGE.md#disposable-plcsim-behavioral-verification) targets PLCSIM Advanced only.

- **Discover the simulator** · [`discover-plc-simulator-capabilities`](generated/COMMAND_REFERENCE.md#discover-plc-simulator-capabilities)
- **Validate inputs** · [`validate-plc-behavior-package`](generated/COMMAND_REFERENCE.md#validate-plc-behavior-package) · [`validate-plc-behavior-vector`](generated/COMMAND_REFERENCE.md#validate-plc-behavior-vector)
- **Run a compile probe** · [`run-plc-code-probe`](generated/COMMAND_REFERENCE.md#run-plc-code-probe)
- **Download to PLCSIM Advanced or run a behavior probe** · [`download-software`](generated/COMMAND_REFERENCE.md#download-software) · [`run-plc-code-behavior-probe`](generated/COMMAND_REFERENCE.md#run-plc-code-behavior-probe)
- **Review evidence and clean up** · [`query-plc-behavior-evidence`](generated/COMMAND_REFERENCE.md#query-plc-behavior-evidence) · [`recover-plc-code-behavior-probe`](generated/COMMAND_REFERENCE.md#recover-plc-code-behavior-probe)

</details>

## WinCC Unified engineering

<details>
<summary><strong>Unified screen creation</strong> · Create an empty screen or copy a template and add objects.</summary>

[Example blueprint for a screen and title](../examples/blueprints/create-unified-screen.json)

- **Inspect available screens and types** · [`list-hmi-screens`](generated/COMMAND_REFERENCE.md#list-hmi-screens) · [`list-hmi-item-types`](generated/COMMAND_REFERENCE.md#list-hmi-item-types)
- **Create or copy** · [`create-hmi-screen`](generated/COMMAND_REFERENCE.md#create-hmi-screen) · [`copy-hmi-screen-from-template`](generated/COMMAND_REFERENCE.md#copy-hmi-screen-from-template) · [`create-hmi-item`](generated/COMMAND_REFERENCE.md#create-hmi-item)

</details>

<details>
<summary><strong>Screen editing and exchange</strong> · Read a screen, compare JSON exports or transfer a WinCCML package.</summary>

[JSON edits](CLI_USAGE.md#apply-hmi-screen-json-edit) · [Standalone WinCCML exchange on V21.1](WINCCML_SCREEN_EXCHANGE.md)

- **Inspect a screen** · [`inspect-hmi-screen-json-capabilities`](generated/COMMAND_REFERENCE.md#inspect-hmi-screen-json-capabilities) · [`get-hmi-screen-json`](generated/COMMAND_REFERENCE.md#get-hmi-screen-json) · [`get-hmi-item-properties`](generated/COMMAND_REFERENCE.md#get-hmi-item-properties)
- **Preview and edit** · [`diff-hmi-json`](generated/COMMAND_REFERENCE.md#diff-hmi-json) · [`apply-hmi-screen-json-edit`](generated/COMMAND_REFERENCE.md#apply-hmi-screen-json-edit) · [`apply-hmi-screen-json-patch`](generated/COMMAND_REFERENCE.md#apply-hmi-screen-json-patch) · [`set-hmi-item-property`](generated/COMMAND_REFERENCE.md#set-hmi-item-property)
- **Exchange JSON** · [`export-hmi-json`](generated/COMMAND_REFERENCE.md#export-hmi-json) · [`import-hmi-json`](generated/COMMAND_REFERENCE.md#import-hmi-json)
- **Exchange WinCCML** · [`export-hmi-screen-winccml`](generated/COMMAND_REFERENCE.md#export-hmi-screen-winccml) · [`import-hmi-screen-winccml`](generated/COMMAND_REFERENCE.md#import-hmi-screen-winccml)

</details>

<details>
<summary><strong>HMI tags and bindings</strong> · Look up exact tag paths and verify which objects use them.</summary>

[Check a Unified screen](#check-a-unified-screen) to compare the bindings with the intended tag paths.

- **Read tags** · [`list-hmi-tags`](generated/COMMAND_REFERENCE.md#list-hmi-tags)
- **Create tables and tags** · [`create-hmi-tag-table`](generated/COMMAND_REFERENCE.md#create-hmi-tag-table) · [`create-hmi-tags`](generated/COMMAND_REFERENCE.md#create-hmi-tags)
- **Exchange tag data** · [`export-hmi-tags`](generated/COMMAND_REFERENCE.md#export-hmi-tags) · [`import-hmi-tags`](generated/COMMAND_REFERENCE.md#import-hmi-tags)

</details>

<details>
<summary><strong>Faceplates and master copies</strong> · Inspect faceplate interfaces and reuse HMI assets.</summary>

[Unified master copies](UNIFIED_MASTER_COPIES_AND_RECIPES.md) require the native V21.1 worker.

- **Inspect a faceplate or test a reversible value change** · [`probe-hmi-faceplate-interface`](generated/COMMAND_REFERENCE.md#probe-hmi-faceplate-interface)
- **Create and reuse master copies** · [`create-hmi-master-copy`](generated/COMMAND_REFERENCE.md#create-hmi-master-copy) · [`copy-hmi-from-master-copy`](generated/COMMAND_REFERENCE.md#copy-hmi-from-master-copy)

</details>

<details>
<summary><strong>HMI alarms</strong> · Review alarm classes, trigger tags and bits before editing discrete alarms.</summary>

[Discrete alarm workflow](../skills/hmi-discrete-alarm-workflow/SKILL.md)

- **Read classes and alarm definitions** · [`list-unified-alarms`](generated/COMMAND_REFERENCE.md#list-unified-alarms) · [`list-unified-discrete-alarms`](generated/COMMAND_REFERENCE.md#list-unified-discrete-alarms) · [`get-unified-discrete-alarm`](generated/COMMAND_REFERENCE.md#get-unified-discrete-alarm)
- **Preview changes or remove one alarm** · [`apply-unified-discrete-alarms`](generated/COMMAND_REFERENCE.md#apply-unified-discrete-alarms) · [`delete-unified-discrete-alarm`](generated/COMMAND_REFERENCE.md#delete-unified-discrete-alarm)

</details>

<details>
<summary><strong>Trending and data logging</strong> · Set sampling intervals and configure logging for one or more tags.</summary>

[Trend logging workflow](../skills/hmi-trend-logging-workflow/SKILL.md)

- **Configure logging** · [`create-hmi-trend`](generated/COMMAND_REFERENCE.md#create-hmi-trend) · [`create-hmi-trends`](generated/COMMAND_REFERENCE.md#create-hmi-trends)
- **Remove logging tags** · [`remove-hmi-logging-tag`](generated/COMMAND_REFERENCE.md#remove-hmi-logging-tag) · [`remove-hmi-logging-tags`](generated/COMMAND_REFERENCE.md#remove-hmi-logging-tags)
- **Delete data logs** · [`delete-hmi-data-log`](generated/COMMAND_REFERENCE.md#delete-hmi-data-log) · [`delete-hmi-data-logs`](generated/COMMAND_REFERENCE.md#delete-hmi-data-logs)

</details>

<details>
<summary><strong>Recipes and parameter sets</strong> · Inspect parameter fields and preview changes to engineering presets.</summary>

[Recipe engineering](UNIFIED_MASTER_COPIES_AND_RECIPES.md) requires the native V21.1 worker.

- **Inspect and patch presets** · [`list-hmi-parameter-set-types`](generated/COMMAND_REFERENCE.md#list-hmi-parameter-set-types) · [`get-hmi-parameter-set-type`](generated/COMMAND_REFERENCE.md#get-hmi-parameter-set-type) · [`apply-hmi-parameter-set-patch`](generated/COMMAND_REFERENCE.md#apply-hmi-parameter-set-patch)

</details>

<details>
<summary><strong>Screen and Runtime checks</strong> · Capture the editor, audit labels and inspect Runtime settings.</summary>

[Capture the Next Gen editor](CLI_USAGE.md#capture-the-next-gen-screen-editor) for a design-time PNG. Runtime behavior needs a separate test.

- **Select the target** · [`list-hmis`](generated/COMMAND_REFERENCE.md#list-hmis) · [`open-unified-hmi`](generated/COMMAND_REFERENCE.md#open-unified-hmi) · [`hmi-status`](generated/COMMAND_REFERENCE.md#hmi-status)
- **Inspect the screen** · [`get-hmi-screen-info`](generated/COMMAND_REFERENCE.md#get-hmi-screen-info) · [`get-hmi-screen-summary`](generated/COMMAND_REFERENCE.md#get-hmi-screen-summary) · [`audit-hmi-label-proximity`](generated/COMMAND_REFERENCE.md#audit-hmi-label-proximity)
- **Capture the editor or inspect settings** · [`capture-hmi-screen`](generated/COMMAND_REFERENCE.md#capture-hmi-screen) · [`get-unified-runtime-settings`](generated/COMMAND_REFERENCE.md#get-unified-runtime-settings)

</details>

## TIA projects and team workflows

<details>
<summary><strong>TIA sessions and projects</strong> · Connect to the intended instance, inspect devices or archive a project.</summary>

[Session and project setup](../README.md#quick-start)

- **Find and connect** · [`list-instances`](generated/COMMAND_REFERENCE.md#list-instances) · [`connect-instance`](generated/COMMAND_REFERENCE.md#connect-instance) · [`connect-portal`](generated/COMMAND_REFERENCE.md#connect-portal) · [`portal-status`](generated/COMMAND_REFERENCE.md#portal-status)
- **Inspect the active project** · [`list-projects`](generated/COMMAND_REFERENCE.md#list-projects) · [`get-project-info`](generated/COMMAND_REFERENCE.md#get-project-info) · [`get-project-tree`](generated/COMMAND_REFERENCE.md#get-project-tree) · [`list-devices`](generated/COMMAND_REFERENCE.md#list-devices)
- **Start TIA or open a project** · [`open-tia-portal`](generated/COMMAND_REFERENCE.md#open-tia-portal) · [`open-project`](generated/COMMAND_REFERENCE.md#open-project) · [`create-project`](generated/COMMAND_REFERENCE.md#create-project) · [`retrieve-project`](generated/COMMAND_REFERENCE.md#retrieve-project)
- **Save or archive** · [`save-project`](generated/COMMAND_REFERENCE.md#save-project) · [`save-as-project`](generated/COMMAND_REFERENCE.md#save-as-project) · [`archive-project`](generated/COMMAND_REFERENCE.md#archive-project)
- **Disconnect or close** · [`disconnect-portal`](generated/COMMAND_REFERENCE.md#disconnect-portal) · [`close-project`](generated/COMMAND_REFERENCE.md#close-project) · [`close-tia-portal`](generated/COMMAND_REFERENCE.md#close-tia-portal)

</details>

<details>
<summary><strong>Diagnostics and validation</strong> · Check the installed worker, API support and project integrity.</summary>

[Project integrity validation](PROJECT_AND_PLC_TAG_VALIDATION.md) requires the native V21.1 worker.

- **Check installation and capabilities** · [`version`](generated/COMMAND_REFERENCE.md#version) · [`doctor`](generated/COMMAND_REFERENCE.md#doctor) · [`capabilities`](generated/COMMAND_REFERENCE.md#capabilities)
- **Compare API profiles** · [`describe-api`](generated/COMMAND_REFERENCE.md#describe-api) · [`diff-api-profile`](generated/COMMAND_REFERENCE.md#diff-api-profile)
- **Inspect project security and safety service availability** · [`inspect-project-security`](generated/COMMAND_REFERENCE.md#inspect-project-security) · [`validate-safety-configuration`](generated/COMMAND_REFERENCE.md#validate-safety-configuration)
- **Validate project integrity** · [`validate-project`](generated/COMMAND_REFERENCE.md#validate-project)

</details>

<details>
<summary><strong>Engineering blueprints</strong> · Validate a JSON file, review its plan and apply approved steps.</summary>

Review [partial failure and recovery](BLUEPRINTS.md#completion-and-partial-failures) before applying a multi-step plan.

- **Blueprint lifecycle** · [`validate-blueprint`](generated/COMMAND_REFERENCE.md#validate-blueprint) · [`plan-blueprint`](generated/COMMAND_REFERENCE.md#plan-blueprint) · [`apply-blueprint`](generated/COMMAND_REFERENCE.md#apply-blueprint)

</details>

<details>
<summary><strong>Languages and translation</strong> · Exchange project texts, library translations and PLC alarm text lists.</summary>

[V21.1 library workbooks and portable alarm texts](PORTABLE_ALARM_AND_LIBRARY_TEXTS.md)

- **Project languages and texts** · [`list-project-languages`](generated/COMMAND_REFERENCE.md#list-project-languages) · [`export-texts`](generated/COMMAND_REFERENCE.md#export-texts) · [`import-texts`](generated/COMMAND_REFERENCE.md#import-texts)
- **Unified text lists** · [`list-unified-text-lists`](generated/COMMAND_REFERENCE.md#list-unified-text-lists)
- **Library translations** · [`export-library-texts`](generated/COMMAND_REFERENCE.md#export-library-texts) · [`import-library-texts`](generated/COMMAND_REFERENCE.md#import-library-texts)
- **PLC alarm text lists** · [`list-plc-alarm-text-lists`](generated/COMMAND_REFERENCE.md#list-plc-alarm-text-lists) · [`get-plc-alarm-text-list-details`](generated/COMMAND_REFERENCE.md#get-plc-alarm-text-list-details) · [`export-plc-alarm-text-list`](generated/COMMAND_REFERENCE.md#export-plc-alarm-text-list) · [`import-plc-alarm-text-list`](generated/COMMAND_REFERENCE.md#import-plc-alarm-text-list)

</details>

<details>
<summary><strong>Libraries and versions</strong> · Find outdated instances, compare versions and reuse master copies.</summary>

- **Access global libraries** · [`list-global-libraries`](generated/COMMAND_REFERENCE.md#list-global-libraries) · [`open-global-library`](generated/COMMAND_REFERENCE.md#open-global-library) · [`close-global-library`](generated/COMMAND_REFERENCE.md#close-global-library)
- **Check types and versions** · [`list-library-types`](generated/COMMAND_REFERENCE.md#list-library-types) · [`get-library-type-versions`](generated/COMMAND_REFERENCE.md#get-library-type-versions) · [`check-library-updates`](generated/COMMAND_REFERENCE.md#check-library-updates)
- **Reuse master copies** · [`list-master-copies`](generated/COMMAND_REFERENCE.md#list-master-copies) · [`copy-library-master-copy`](generated/COMMAND_REFERENCE.md#copy-library-master-copy) · [`copy-from-master-copy`](generated/COMMAND_REFERENCE.md#copy-from-master-copy)

</details>

<details>
<summary><strong>Version control (VCI)</strong> · Compare mapped objects and synchronize with a workspace.</summary>

Check the [VCI object and direction matrix](VCI_OBJECT_WORKFLOW.md#choose-the-operation) for the active Portal release.

- **Manage workspaces** · [`list-vci-workspaces`](generated/COMMAND_REFERENCE.md#list-vci-workspaces) · [`get-vci-workspace`](generated/COMMAND_REFERENCE.md#get-vci-workspace) · [`create-vci-workspace`](generated/COMMAND_REFERENCE.md#create-vci-workspace) · [`delete-vci-workspace`](generated/COMMAND_REFERENCE.md#delete-vci-workspace)
- **Inspect mappings and supported formats** · [`list-vci-mappings`](generated/COMMAND_REFERENCE.md#list-vci-mappings) · [`get-vci-block-formats`](generated/COMMAND_REFERENCE.md#get-vci-block-formats) · [`get-vci-block-status`](generated/COMMAND_REFERENCE.md#get-vci-block-status) · [`get-vci-object-capabilities`](generated/COMMAND_REFERENCE.md#get-vci-object-capabilities)
- **Export or connect objects** · [`export-vci-block`](generated/COMMAND_REFERENCE.md#export-vci-block) · [`connect-vci-block`](generated/COMMAND_REFERENCE.md#connect-vci-block) · [`export-vci-object`](generated/COMMAND_REFERENCE.md#export-vci-object) · [`connect-vci-object`](generated/COMMAND_REFERENCE.md#connect-vci-object)
- **Synchronize** · [`sync-vci-block`](generated/COMMAND_REFERENCE.md#sync-vci-block) · [`sync-vci-blocks`](generated/COMMAND_REFERENCE.md#sync-vci-blocks) · [`sync-vci-plc`](generated/COMMAND_REFERENCE.md#sync-vci-plc) · [`sync-vci-object`](generated/COMMAND_REFERENCE.md#sync-vci-object)

</details>

<details>
<summary><strong>Multiuser and Project Server</strong> · Check local session ownership and conflicts before saving edits.</summary>

Check in from the owning TIA Portal UI. The toolkit blocks automated check-in. [Multiuser setup](MULTIUSER_AGENT_BOOTSTRAP.md)

- **Find servers and projects** · [`list-multiuser-servers`](generated/COMMAND_REFERENCE.md#list-multiuser-servers) · [`list-multiuser-projects`](generated/COMMAND_REFERENCE.md#list-multiuser-projects) · [`get-multiuser-status`](generated/COMMAND_REFERENCE.md#get-multiuser-status)
- **Configure a server or add a project** · [`ensure-multiuser-server`](generated/COMMAND_REFERENCE.md#ensure-multiuser-server) · [`add-project-to-multiuser-server`](generated/COMMAND_REFERENCE.md#add-project-to-multiuser-server)
- **Inspect sessions** · [`list-multiuser-sessions`](generated/COMMAND_REFERENCE.md#list-multiuser-sessions) · [`get-multiuser-session-status`](generated/COMMAND_REFERENCE.md#get-multiuser-session-status)
- **Create or save a local session** · [`create-multiuser-session`](generated/COMMAND_REFERENCE.md#create-multiuser-session) · [`save-multiuser-session`](generated/COMMAND_REFERENCE.md#save-multiuser-session)
- **Check-in guidance** · [`commit-multiuser-session`](generated/COMMAND_REFERENCE.md#commit-multiuser-session)

</details>

<details>
<summary><strong>CLI scripts and MCP agents</strong> · Run repeatable checks in a script or connect a local MCP client.</summary>

Use the same engineering command names in [CLI scripts](CLI_USAGE.md#script-mode) and [MCP clients](mcp-client-configs/README.md). Cancellation can replace the worker. Verify the project again after reconnecting.

- **MCP session tools only** · [`operation-status`](generated/MCP_TOOL_REFERENCE.md#infrastructure-tools) · [`cancel-operation`](generated/MCP_TOOL_REFERENCE.md#infrastructure-tools) · [`reset-session`](generated/MCP_TOOL_REFERENCE.md#infrastructure-tools)

</details>

## Examples

### Check a Unified screen

Suppose an overview displays three pumps. Each pump has a run indicator, a fault indicator and a frequency display. The header pressure tag drives a pressure display. Tank level drives both the fill and a numeric display. That gives **11 distinct tags and 12 bindings**.

In a [connected MCP client](mcp-client-configs/README.md), try this read-only request with the names from your own project.

> Inspect the CoolingOverview screen and the CoolingWater tag table. List each object, property and tag path. Check that each pump uses its own run, fault and frequency tags. Verify that the tank fill and numeric display share the same level tag. Report missing or mismatched bindings. Make no changes.

Use `list-hmi-tags` to identify the exact paths and `get-hmi-screen-json` to inspect the screen. Check the mapping for each object. Two swapped Boolean tags can leave the total unchanged.

### Validate blueprints from a script

After [installing the toolkit](../README.md#quick-start), run this PowerShell example from the repository root. It checks the [example blueprints](../examples/blueprints) without applying changes to TIA Portal. Each call passes the full file path to the worker.

```powershell
$cli = Join-Path $env:ProgramFiles 'OpenTiaToolkit\cli\OpenTiaToolkit.CLI.exe'
Get-ChildItem -LiteralPath .\examples\blueprints -Filter *.json -File | ForEach-Object {
    $result = & $cli validate-blueprint "--blueprint-path=$($_.FullName)" --format json
    $check = $result | Out-String | ConvertFrom-Json
    [pscustomobject]@{
        File = $_.Name
        Valid = ($LASTEXITCODE -eq 0 -and $check.success)
        Message = $check.message
    }
}
```

A valid file can still reference devices or tags missing from your project. [Review the plan](BLUEPRINTS.md#safe-workflow) against the intended target before applying anything. Use [CLI script mode](CLI_USAGE.md#script-mode) for commands that need to share a Portal connection.

[Full command reference](generated/COMMAND_REFERENCE.md) · [MCP tool reference](generated/MCP_TOOL_REFERENCE.md) · [Machine-readable catalog](generated/command-catalog.json)
