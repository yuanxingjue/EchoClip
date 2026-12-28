# Contributing to EchoClip

Thanks for helping improve EchoClip. The project targets Windows 11 x64 and uses C# / .NET 10 with WinUI 3.

## Development setup

1. Install the .NET 10 SDK and Visual Studio Build Tools with the Windows SDK components required by WinUI 3.
2. From the repository root, run:

   ```powershell
   dotnet test tests\EchoClip.Core.Tests\EchoClip.Core.Tests.csproj -c Release
   dotnet build src\EchoClip\EchoClip.csproj -c Release -p:Platform=x64
   ```

3. To create a self-contained publish directory:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1
   ```

The publish script prefers a repository-local `.tools\dotnet` SDK, then `.tools\dotnet` in the parent workspace container, then a `dotnet` executable on `PATH`.

## Pull requests

- Keep the change focused and explain the user-visible behavior in the PR summary.
- Add or update tests in `tests/EchoClip.Core.Tests` for search, storage, configuration, retention, or encryption changes.
- Keep UI strings consistent with the existing Chinese UI unless a localization change is in scope.
- Update `CHANGELOG.md` and relevant docs when behavior or configuration changes.

## Sensitive data

Never attach a real `history.db`, `db.key`, `config.json` containing secrets, or clipboard contents to an issue or pull request. Use synthetic text when reproducing a bug. See `SECURITY.md`.
