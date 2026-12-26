# VisualSwift

Version **1.8.0**.

Swift language support for Microsoft Visual Studio on Windows, powered by SourceKit-LSP and Swift Package Manager.

## Installation

Build Release installers with:

```powershell
.\scripts\build-installers.ps1
```

Packages are written to `artifacts/installers`:

- `VisualSwift-1.8.0-universal.vsix` for ARM64 and x86_64.
- `VisualSwift-1.8.0-arm64.vsix` for ARM64.
- `VisualSwift-1.8.0-x86_64.vsix` for x86_64.

Choose one package, close Visual Studio, double-click the VSIX, and select the target IDE instance. All variants share one extension identity and support upgrades from earlier versions. SHA-256 checksums and package validation results are included alongside the installers. Packages are unsigned; VSIX Installer may show an unverified publisher.

The manifest targets Visual Studio Community, Professional, and Enterprise 17.14 through 18.x. The measured runtime environment is Visual Studio 2026 on Windows ARM64 with Swift 6.4. Visual Studio 2022 and x86_64 runtime compatibility have not been verified.

Install the matching Windows Swift toolchain, SDK, and Visual Studio C++ build tools separately and configure their environment before launching Visual Studio. Swift executables are not bundled. Project templates additionally require Visual Studio C++ project support; existing packages can be edited using Open Folder.

To uninstall, open **Extensions > Manage Extensions > Installed**, select **VisualSwift**, and choose **Uninstall**. Close all Visual Studio windows so VSIX Installer can apply the removal, then restart the IDE. To update, close Visual Studio and install the newer VSIX; uninstalling the older version first is normally unnecessary because the extension identity is unchanged.

## Features

- Swift completion, syntax highlighting and diagnostics.
- Native Visual Studio Quick Info with symbol icons, colored signatures and documentation.
- Multiple Swift projects per solution, with independent language servers, toolchains, build profiles and Test Explorer containers. F5 follows the startup project.
- Code Search, Go To Definition, type navigation and Find All References.
- Call Hierarchy and Type Hierarchy in the Swift window, with source navigation and call sites.
- Rename across files.
- SourceKit-LSP Code Actions and compiler Fix-it through Quick Actions (`Ctrl+.`).
- Signature Help and configurable Inlay Hints.
- Format Document, Format Selection and optional format on save.
- Semantic highlighting with independent controls for types, functions and variables.
- Optional SwiftLint checks on save with navigable warnings and errors in Error List.
- Environment Doctor for Swift, SwiftPM, SourceKit-LSP, the formatter, LLDB, MSVC, SDKs and SwiftLint.
- SwiftPM tests in Test Explorer (XCTest and Swift Testing).
- **Run Swift Test** in the editor context menu runs the XCTest method or Swift Testing `@Test` function at the caret and reports the result in Test Explorer.
- Console and library project templates with Build/Rebuild/Clean.
- **Swift + C++ Console Application** template with a C++17 library, public headers and SwiftPM interoperability.
- **Add > New Item > Swift File** with SwiftPM target selection.
- **File > New > File > Swift File** for a standalone source file.
- SwiftPM dependencies in Solution Explorer: add packages and products, resolve, update and remove with manifest preview.
- **Swift Project Settings** in Solution Explorer: Debug/Release build flags, compilation conditions and launch profiles.
- Per-configuration C++ interoperability override: use **From Package.swift** or **Enabled for all Swift targets** in the project's Build settings.
- LLDB debugging: F5, breakpoints, stepping, Call Stack, Locals and Watch.
- Automatic language server refresh when Swift files are added, removed or renamed.
- Package-scoped refresh keeps the other projects' language servers running.
- Automatic recovery after SourceKit-LSP exits, including replay of open files and unsaved edits. Recovery stops after three attempts within two minutes; the Swift window shows the status and failure reason. Use **Restart** to retry after correcting the problem.

Open **Extensions > Swift** for toolchain, language server, package, debug and output settings. Use the **Project** selector to inspect a specific Swift package; editor navigation also selects the corresponding project. Project folders inside solution folders are supported.

For a mixed-language project, search for **Swift + C++** in **File > New > Project**. The template separates `Sources/App` and `Sources/CppMath`, imports the public `CppMath.h` header and prints `Swift + C++: 42`. SwiftPM builds both targets; Visual Studio's native C++ editor handles `.cpp` and `.h` files. F5 generates DWARF symbols for the local C/C++ targets as well as Swift. The interoperability override applies to all Swift targets, including tests; leaving it at **From Package.swift** preserves the manifest's per-target settings. C++ dependencies and the language standard remain defined in `Package.swift`.

## Editor and diagnostics

Open **Extensions > Swift > Editor**. Choose **Global** or **Workspace** and click **Apply** to save the displayed options. Workspace settings take precedence. **Use Global** clears the current project's editor overrides.

- **Format Swift files on save** is off by default. For a saved path ending in `.swift`, VisualSwift sends the editor text to the selected toolchain's `swift-format.exe` before saving. The nearest `.swift-format` file controls formatting. If the formatter fails, times out or the buffer changes during formatting, the normal save continues without applying its result.
- **Semantic highlighting** uses the Visual Studio theme and SourceKit-LSP symbol categories. All three groups start enabled. Applying changes to the groups restarts the language client. Clear all three to keep only syntax highlighting. The exact categories depend on the toolchain.
- **Run SwiftLint after saving** is off by default. Download the Windows ZIP matching your architecture from [SwiftLint releases](https://github.com/realm/SwiftLint/releases), extract it and select `swiftlint.exe` with **Browse**, or add its directory to PATH before launching Visual Studio. The executable path is global. The plugin runs SwiftLint on the saved file from the package root with the project's `.swiftlint.yml` settings. Double-click a finding in **View > Error List** to navigate to the source. Resaving or closing the document clears its previous results. The plugin does not apply lint fixes.

Open **Extensions > Swift > Environment Doctor** and choose **Run diagnostics** to check the saved toolchain selection. A missing optional tool only affects its associated feature. The **Output** page shows formatter and linter failures.

## Example

[`WinSDKCounter`](samples/WinSDKCounter) is a native Windows GUI application written
in Swift using WinSDK directly. Click the button to increment the counter in the
window title. Open its folder in Visual Studio with VisualSwift installed, or run
it from the repository root:

```powershell
swift run --package-path samples/WinSDKCounter -Xswiftc -use-ld=lld
```

See the [example README](samples/WinSDKCounter/README.md) for details.

## Build and verification

Building requires Windows, Visual Studio, an installed Swift toolchain/SDK, and pinned NuGet dependencies. Probes require .NET SDK 10. The VSIX targets .NET Framework 4.7.2. The build script locates installed Visual Studio TestWindow interfaces with vswhere.

Internal Swift packages used by verification scripts live in `tools/Fixtures`.

```powershell
.\scripts\build.ps1
.\scripts\build-installers.ps1
.\scripts\test-lsp.ps1
.\scripts\test-lsp-recovery.ps1
dotnet run --project tools\VisualSwift.CoreChecks -- (Split-Path (Get-Command swift.exe).Source) ("artifacts\editor-" + [guid]::NewGuid()) (Get-Command swiftlint.exe).Source
.\scripts\test-debug.ps1
.\scripts\test-tests.ps1
.\scripts\test-templates.ps1 -InstanceId YOUR_INSTANCE_ID -Platform ARM64
```

The development VSIX is in `src\VisualSwift.VisualStudio\bin\Debug\net472`. Probe reports are in `artifacts`. Test adapter checks expect intentional failures and skips in the smoke fixture. Installer checks validate contents, manifests, architecture targets, and AnyCPU assemblies; they do not establish runtime compatibility on untested machines.

Recovery checks cover initialization callbacks, unsaved incremental edits, file creation/rename/deletion, retry limits and cancellation. They also terminate a real SourceKit-LSP process and verify recovery and new-file completion while another package's server keeps running. Adding or removing projects from the solution still reconnects the full language client; source file changes refresh only their package.

The final SwiftLint argument to CoreChecks is optional. Omit it to skip the live lint check. Use a new fixture directory for each run. The editor checks exercise formatter output, line endings, Unicode text, settings, semantic token positions, tool diagnostics and SwiftLint reports. Check save events, Error List navigation and rendered colors in Visual Studio separately.

To deploy to an isolated development profile:

```powershell
.\scripts\deploy-prototype.ps1 -InstanceId YOUR_INSTANCE_ID -RootSuffix VisualSwiftClean
```

Launch the corresponding Visual Studio instance with `/RootSuffix VisualSwiftClean` and open a SwiftPM package. Logs are written to `%TEMP%\VisualSwift\client-<pid>.log`; test XML attachments are retained under `<package>\.vs\VisualSwift\TestResults`.

## License

Copyright 2026 jowtheshiba. Original code is licensed under the [Apache License, Version 2.0](LICENSE). See [NOTICE](NOTICE).

The Swift TextMate grammar derives from jtbandes/swift-tmlanguage revision `88500a474365c5bda55588258cb585a1f275529e`, with adaptations for typed throws and module selectors. Its MIT license is preserved in `src/VisualSwift.VisualStudio/Grammars/LICENSE.swift-tmlanguage.md`. The test adapter bundles Newtonsoft.Json 13.0.3 with its MIT license preserved in `src/VisualSwift.TestAdapter/LICENSE.Newtonsoft.Json.md`.
