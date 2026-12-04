# Agent instructions

- Use basic ASCII in code, comments, and XML documentation. Preserve existing diacritics and those required by a shared header.
- Follow `.editorconfig` and preserve the file's line endings and final newline.
- Keep code comments brief and on one line when possible.
- Preserve unrelated changes, including staged work. Commit only when requested.
- Run `.\eng\Format-Modified.ps1` from the repository root before committing.
- Run `git diff --check` before finishing.

Run these commands from the repository root in PowerShell on Windows.

| Task | Command |
| --- | --- |
| Build and run the managed smoke checks | `.\Test.ps1 -Configuration Debug` |
| Build an unsigned x64 Native AOT MSIX | `.\Build.ps1 -Platform x64 -Aot` |
| Deploy the x64 Native AOT package and reload Command Palette | `.\eng\Test-Package.ps1 -Platform x64 -Aot` |

Build and deployment prerequisites, ARM64 options, and VM testing are in the [development guide](docs/dev/README.md).
