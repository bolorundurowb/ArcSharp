# Installer

**Status: planned.** The installer is part of M13 step 5. The plan for the
release that carries it is in [Distribution](distribution.md). This document
describes the proposed installer. The current releases ship portable ZIPs and
the SDK requires `ArcSharpCompilerPath`. Installer discovery through
`ARCSHARP_HOME` is part of the proposed work.

The plan uses [PolyInstall](https://github.com/bolorundurowb/PolyInstall), a
generator that turns a YAML manifest and a payload folder into a native
installer. The manifest below was drafted for PolyInstall `v2.3.0`.

## What the installer does

For each platform the installer:

1. shows the welcome page and a location page, and proposes `{LocalAppData}/ArcSharp`,
2. copies the portable compiler payload described in [Distribution](distribution.md#what-an-install-contains),
3. sets `ARCSHARP_HOME` to the install root (Windows only, for now, see [the gaps](#gaps-in-polyinstall)),
4. adds the install root to `PATH`, so `arcsharp` runs from a new terminal,
5. registers an uninstaller and an entry in Add/Remove Programs (Windows, with `register_arp: true`).

The installer does not check for clang, the Microsoft linker, Xcode Command
Line Tools, the LLVM library, or the .NET 11 runtime. Its finish page points to
the [getting started](../getting-started.md) guide for them.

## Targets and outputs

| Target | Installer | Built on |
|---|---|---|
| `windows-x64` | Windows `.exe` | A Linux runner, with the Windows stub from `stub-rids` |
| `linux-x64` | AppImage | Linux with `mksquashfs` |
| `osx-arm64` | DMG | macOS with `hdiutil` |

PolyInstall names each file from `build.output_name`. The default is
`{name}-{target}`. The release workflow keeps that default, so the Windows file
is `ArcSharp-windows-x64.exe`.

Linux ARM64 is not in the first release. Check PolyInstall's AppImage support
for that target before adding it.

## Manifest

The release workflow writes this manifest before it runs PolyInstall. The
`files` entry reads a payload folder that the workflow prepares from the
archive contents. The entries for `payload` and the version are placeholders
for the release.

```yaml
# yaml-language-server: $schema=https://bolorundurowb.github.io/PolyInstall/schema/v1.json
metadata:
  name: ArcSharp
  version: 0.1.0
  publisher: ArcSharp contributors
build:
  output_dir: dist
  compression: brotli
  targets:
    - windows-x64
    - linux-x64
    - osx-arm64
  windows:
    install_scope: user
    register_arp: true
  linux:
    package: appimage
  macos:
    package: dmg
ui:
  theme: system
  wizard_steps:
    - type: welcome
      title: Welcome
    - type: destination
      title: Install location
      default_path: "{LocalAppData}/ArcSharp"
    - type: progress
      title: Installing
    - type: finish
      title: Complete
files:
  - source_dir: payload
    include:
      - "**/*"
tasks:
  post_install:
    - action: add_to_path
      parameters:
        path: "{AppDir}"
        scope: user
    - require: os.isWindows
      action: write_registry
      parameters:
        key_path: "HKCU\\Environment"
        value_name: ARCSHARP_HOME
        value: "{AppDir}"
        value_kind: string
```

Three points about the manifest:

- `{AppDir}` is the folder the user chose, which is the install root. Both tasks
  use it, so a user who changes the location gets a matching `PATH` entry and
  variable.
- `add_to_path` runs on all three platforms. With `scope: user`, PolyInstall
  appends an `export PATH=...` line to the shell profile on Linux and macOS, and
  it records the addition so uninstall can remove it.
- The `write_registry` task is a stopgap. It sets `ARCSHARP_HOME` on Windows
  only. See the gaps below.

Setting `ui.mode: silent` builds an installer with no wizard. A silent
installer accepts `--install-dir`, `--features`, and `--accept-eula`, so a
script can install ArcSharp in a chosen folder.

## Gaps in PolyInstall

These gaps stop the installer from meeting the plan. Each one needs a change in
PolyInstall, which this repository does not control.

**The variable is not removed on uninstall.** Tasks that run at install time
are not recorded in `.polyinstall/install-state.json`, and `write_registry` is
not allowed in the uninstall phases. Uninstall therefore leaves
`ARCSHARP_HOME` behind, pointing at a folder that no longer exists. The
`add_to_path` action avoids this, because PolyInstall records each `PATH`
addition and removes it on uninstall. An environment-variable action that works
the same way would close the gap.

**Linux and macOS cannot get the variable at all.** PolyInstall has no action
that sets an environment variable outside Windows. An action that wrote an
`export` line to the shell profile, or to `/etc/profile.d` and `/etc/paths.d`
for machine scope, would cover both platforms, and it would reuse the existing
profile logic in `PosixPathPal`.

**Prerequisites cannot be checked.** A task's `require` tests only the
operating system. The installer cannot tell whether clang or the Microsoft
linker is present. The compiler can report that when a build runs, and a
future `doctor` command could check it before any build. That command is
outside this milestone.

Until PolyInstall closes the first two gaps, the `PATH` entry is the one part
that works on every platform. A future SDK change could look for `arcsharp` on
`PATH` when `ARCSHARP_HOME` is not set, which would let the `PATH` entry stand
in for the variable.

## Uninstall

On Windows with `register_arp: true`, the installer copies an uninstaller to the
install root and registers it in Add/Remove Programs. Uninstall removes the
files that the installer recorded and the `PATH` entry. It does not remove the
`ARCSHARP_HOME` value, which is the first gap above.

On Linux and macOS, uninstall removes the recorded files and the `PATH` lines
that the installer added.

## Release steps

The proposed `installer` job would use these steps.

1. Download the archive for each target and unpack it into `payload/`.
2. Install PolyInstall with the pinned setup action:

   ```yaml
   - uses: bolorundurowb/PolyInstall/.github/actions/setup-polyinstall@v2.3.0
     with:
       version: v2.3.0
       stub-rids: "win-x64 linux-x64 osx-arm64"
   ```

3. Run `polyinstall build installer.yaml --base <folder>` for each target that
   the host can package. The AppImage and DMG need a Linux or macOS host, so the
   release runs those builds on their own runners.
4. Attach the installers to the GitHub release that the `publish` job creates.

## Verification

Nothing in this document is built yet. The workflow, the manifest, and the
`ARCSHARP_HOME` task need a test install on each platform before the first installer
release. That test should check the install root, the `PATH` entry, the
variable on Windows, and a clean uninstall on each platform. It should also check
that the uninstall removes the `PATH` line. When the PolyInstall gaps are closed,
the test should check that the variable is removed too.
