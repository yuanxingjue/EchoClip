## Summary

<!-- What problem does this change solve? Link related issues when applicable. -->

## Type of change

- [ ] Bug fix
- [ ] Feature
- [ ] Documentation or build tooling
- [ ] Refactor without behavior change

## Verification

- [ ] `dotnet test tests/EchoClip.Core.Tests/EchoClip.Core.Tests.csproj -c Release`
- [ ] `dotnet build src/EchoClip/EchoClip.csproj -c Release -p:Platform=x64`
- [ ] Manual UI check, if appearance, shortcuts, clipboard, or paste behavior changed

## Checklist

- [ ] No clipboard contents, encryption keys, databases, logs, or local configuration are included.
- [ ] User-facing documentation and `CHANGELOG.md` are updated when behavior or configuration changes.
- [ ] The change keeps clipboard capture local-only and plain-text-only unless explicitly approved.
