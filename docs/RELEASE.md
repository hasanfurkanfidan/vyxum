# Releasing an update

This page is for the people who build and sign Vyxum releases. Customers never see it.

An installed Vyxum accepts an update only from a `.vxupdate` file signed with the Vyxum **update key**. The update key is
not the license key: the two lists of trusted public keys are separate (`TrustedUpdateKeys` and `TrustedKeys` in
`src/Platform/Vyxum.Licensing`), and the signed data carries a different label, so a license key can never sign an update
and an update key can never sign a license. There is no download: the file is sent to the customer by Vyxum
(e-mail, USB stick) and chosen in Settings > About > Update.

## The private key stays offline

- Make the key once with the license tool, on a computer that is not in a git working tree or a synced folder:
  `vyxum-license keygen --out <folder> --key-id vxu-2026-1`. Use a key id that starts with `vxu-`.
- The private key file (`vxu-2026-1.private.pem`, password protected) and its password are kept offline (for example a USB
  stick in a safe place, two copies). Never put them in a repository, an e-mail, a chat or a cloud folder.
  If the key is lost, installed copies cannot be updated from the application any more; customers then use the setup file.
- Only the public half goes into the repository: add the line from `vxu-2026-1.public.txt` to
  `src/Platform/Vyxum.Licensing/TrustedUpdateKeys.cs`. Keep old entries so older packages stay valid. Until a key is
  added, a build refuses every package.

## Making an update

1. Build the setup as usual (`installer\build-installer.ps1`), which writes `VyxumSetup-<version>.exe`.
2. Sign it (the tool asks for the key password, or reads `VYXUM_LICENSE_KEY_PASSWORD`):

   ```
   vyxum-license sign-update --setup VyxumSetup-1.4.0.exe --version 1.4.0 --min-version 1.0.0 ^
       --key D:\keys\vxu-2026-1.private.pem --key-id vxu-2026-1
   ```

   This writes `VyxumUpdate-1.4.0.vxupdate` next to the setup (never overwriting) and checks it by reading it back.
   `--min-version` is the oldest installed version the update may be applied to; leave it out for any.
3. Give the customer the `.vxupdate`. The setup `.exe` alone keeps working too.

The version must be higher than the installed one (a pre-release such as `1.5.0-beta.1` is lower than `1.5.0`). The
version in the package should match the setup's own version.

## What the package is

A zip with `manifest.json` (product, version, minimum version, created time, setup file name, size, SHA-256, key id),
`manifest.sig` (base64 ECDSA P-256 / SHA-256 signature over a fixed label plus the exact manifest bytes) and the setup exe.
The installed Vyxum checks the signature, the product, the size and SHA-256 of the exe, and the version rules.

## How the install runs on Windows

The Vyxum Web service runs as a virtual service account without administrator rights, so it cannot start a setup (which
needs them). The installer therefore registers a scheduled task "Vyxum Update" that runs as SYSTEM and fires on the
Application event source "Vyxum Update", ID 100. After the backup, the service writes `updates\pending.json` and raises
that event. The task runs `Vyxum.Host.exe --apply-update`, which

1. reads the request (it must be less than 15 minutes old and is deleted at once, so one request starts one setup),
2. copies the staged package into a SYSTEM-only temporary folder (`C:\Windows\Temp\vyxum-update-<id>`),
3. verifies that copy again with the compiled-in update keys and extracts the setup there while hashing it,
4. checks the version rules against the running version,
5. starts the extracted setup with `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /CLOSEAPPLICATIONS /LOG="...\logs\update-<stamp>.log"`.

The data folder is writable by the web service, so nothing in it is run directly: SYSTEM only runs a file it has just
verified in a folder that only administrators and SYSTEM can change. The setup is a child of the task, not of the service,
so it survives the service being stopped by the setup.
