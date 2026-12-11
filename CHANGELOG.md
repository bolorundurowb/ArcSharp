# Changelog

## 0.3.1

### Added

- Pass compiler arguments in response files using `@<file>`. Each line supplies one argument, including paths with spaces. ([#70](https://github.com/bolorundurowb/ArcSharp/pull/70))
- Use `--origin <label>` to label subsequent source inputs. The compiler includes the origin in missing-source errors. ([#70](https://github.com/bolorundurowb/ArcSharp/pull/70))
- Include a README with installation and usage instructions in the SDK NuGet package.

### Changed

- Run sample verification only for relevant changes on pull requests. Tagged releases still run the full verification matrix. ([#72](https://github.com/bolorundurowb/ArcSharp/pull/72))
- Publish the GitHub release after both NuGet pushes succeed. Test the SDK package with each compiler archive during release verification. ([#71](https://github.com/bolorundurowb/ArcSharp/pull/71))

## 0.3.0

### Added

- Add the ArcSharp language server with editor diagnostics and navigation. ([#66](https://github.com/bolorundurowb/ArcSharp/pull/66))
- Add per-user installers for Windows x64, Linux x64 and macOS ARM64. ([#64](https://github.com/bolorundurowb/ArcSharp/pull/64))
- Publish the user guides on GitHub Pages. ([#65](https://github.com/bolorundurowb/ArcSharp/pull/65))
