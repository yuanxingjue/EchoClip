# Security policy

EchoClip stores clipboard history locally. SQLCipher encrypts the database and a random key is protected with Windows DPAPI in the current user's scope.

## Reporting a vulnerability

Please do not open a public issue for a security vulnerability. Use GitHub's private vulnerability reporting for this repository if it is enabled, or contact the repository owner privately.

Include the affected version, Windows version, reproduction steps, and impact. Do not include real clipboard contents, database files, encryption keys, or personal data.

## Scope and limitations

- Encryption protects data at rest against other Windows users and offline access to the database files. It does not protect against malware running as the signed-in user while EchoClip is unlocked.
- Clipboard content is held in process memory while the app is running.
- Apps that copy sensitive data should mark it with the standard Windows clipboard exclusion formats. Exclusion is best-effort and cannot guarantee that every password manager opts out.
- The app does not upload or sync clipboard history. Network access is not part of normal operation.
