# ArcSharp agent skills

These [Agent Skills](https://agentskills.io/) help coding assistants work with
ArcSharp applications. They are plain Markdown and require no additional tools.

| Skill | Use it for |
|---|---|
| [arcsharp-build](arcsharp-build/SKILL.md) | Creating, porting, building and troubleshooting applications and source libraries |
| [arcsharp-memory](arcsharp-memory/SKILL.md) | Designing ownership, finding cycles and understanding ARC accounting |

## Install

Choose the tag matching your compiler release once the skills are available
in a release, or use the current checkout when developing against it. Copy
each entire skill directory into the project or personal skills directory
supported by your assistant. For example, from an ArcSharp checkout on a
Unix-like system, to install into a consumer project:

```sh
mkdir -p /path/to/project/.agents/skills
cp -R skills/arcsharp-build skills/arcsharp-memory /path/to/project/.agents/skills/
```

In tools supporting Agent Skills, ask for the skill by name or describe the
task. Consult your tool's documentation for supported installation paths.
For assistants without skill discovery, supply the relevant SKILL.md as
context alongside the matching ArcSharp documentation.

Compiler and runtime contributors should also read the repository's
[AGENTS.md](../AGENTS.md).

## NuGet distribution assessment

The SDK and analyser packages ship with the compiler release. Including the
consumer skills in both packages would provide an inexpensive way to obtain
version-matched guidance, including for people who use the analyser in an
ordinary .NET project.

NuGet/MSBuild permits packaging Markdown as ordinary files with a custom
package path. For both existing package projects, the proposed item is:

```xml
<None Include="../../skills/**/SKILL.md" Pack="true" PackagePath="skills/" />
```

The relative paths match both existing package project locations. Keep the
files under skills/ in the package archive, alongside existing package
assets. This preserves the skill directory structure without adding
compilation inputs or runtime dependencies.

A local .NET 11 packaging probe used these two skill files, checked that the
archive contained skills/arcsharp-build/SKILL.md and
skills/arcsharp-memory/SKILL.md, then restored it into an isolated NuGet
package cache. Both files were extracted under the package version directory;
neither was copied into the consuming project.

**Recommendation:** bundle passive, version-matched skill files in
ArcSharp.Sdk and ArcSharp.Analyzers and advertise the installation path in
their package readmes. Agent discovery differs between clients and NuGet
normally extracts packages into its cache. Users can explicitly copy the
versioned skill folders from that cache or install from the repository.
Avoid automatic build targets that write to project or personal agent
configuration directories, as restore and build should remain independent
of the developer's assistant. A dedicated skills package would add another
versioned artefact without improving discovery.

The existing package definitions remain unchanged pending the distribution
decision. The probe established the package-file mechanism; the production
SDK and analyser packages have not been rebuilt with the proposed item.
A future packaging change should check archive contents and the existing
local-feed verification suites for both packages.

References:

- [NuGet pack and restore MSBuild targets](https://learn.microsoft.com/en-us/nuget/reference/msbuild-targets)
- [NuGet global packages and cache folders](https://learn.microsoft.com/en-us/nuget/consume-packages/managing-the-global-packages-and-cache-folders)
- [Agent Skills overview](https://agentskills.io/)
- [GitHub Copilot agent skill locations](https://docs.github.com/en/copilot/concepts/customizations/agent-skills)
