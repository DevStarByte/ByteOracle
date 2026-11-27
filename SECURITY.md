# Security policy

ByteOracle stores sensitive information, so security reports are taken seriously.

## Reporting a vulnerability

Please **do not open a public issue** for security problems. Use GitHub's
[private vulnerability reporting](../../security/advisories/new) for this repository instead.

Helpful details:
- what is affected (vault encryption, key handling, file storage, the app itself)
- steps to reproduce, or a proof of concept
- the version (commit) and operating system

You will get an acknowledgement, and fixes are prioritised by impact.

## Scope

In scope: confidentiality of vault contents, key derivation and handling, data written outside the
vault, and anything that lets someone read or alter a vault without the password or recovery key.

Out of scope: attacks that require full control of the unlocked machine while the vault is open
(for example a keylogger or a memory dump of the running app), and forgetting both the password and
the recovery key, which is unrecoverable by design.

## Status

ByteOracle is in early development and its cryptographic design has not been independently audited.
See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the security model.
