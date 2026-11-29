# Security policy

## Supported versions

Only the latest release gets fixes. Older versions are not patched; update to
the newest release from the
[Releases page](https://github.com/Ayrton09/PakRatModern/releases/latest).

| Version | Supported |
| ------- | --------- |
| 1.3.x (latest) | Yes |
| Older | No |

## Reporting a vulnerability

Please **do not open a public issue** for security problems.

Report them privately through GitHub instead:
[Report a vulnerability](https://github.com/Ayrton09/PakRatModern/security/advisories/new)
(Security tab → *Report a vulnerability*).

Useful things to include:

- the PakRat Modern version (Help → About, or `pakrat_modern.ps1 --version`);
- whether it affects the GUI, the command line tool, or both;
- steps to reproduce, and if possible a small BSP or ZIP that triggers it.

You should get an answer within a week. Once the problem is confirmed, a fixed
release is published and the advisory is made public with credit to you,
unless you prefer to stay anonymous.

## Scope

PakRat Modern opens BSP files that often come from strangers, so these count
as security problems:

- a crafted BSP or PAK that makes either tool write outside the chosen folder,
  crash in a way that loses the user's data, or use unbounded memory or time;
- a save that corrupts the map or silently drops or changes embedded files;
- a release download whose hash or build attestation does not match.

Maps that are simply broken and refused with an error message are not
vulnerabilities; please open a normal issue for those.

## Verifying a download

Each release lists the SHA-256 of its files and is built by GitHub Actions with
a signed build provenance attestation:

```
gh attestation verify PakRatModern-release.zip -R Ayrton09/PakRatModern
```
