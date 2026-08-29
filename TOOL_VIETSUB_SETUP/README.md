# TOOL_VIETSUB_SETUP

This project owns installer and release packaging. The updater runtime itself is
inside `TOOL_VIETSUB_APP/TOOL_VIETSUB_UPDATER`.

Normal solution builds do not require Inno Setup. To create a real release,
install Inno Setup 6 and run:

```powershell
.\TOOL_VIETSUB_SETUP\Publish-Release.ps1 `
  -ManifestPrivateKeyPath C:\secure\tool-vietsub-update-private.pem `
  -Version 1.0.0 `
  -CertificateThumbprint YOUR_CODE_SIGNING_CERTIFICATE_THUMBPRINT
```

The private RSA manifest key must stay outside the repository. The workflow:

1. derives the public update key and embeds it in the desktop publish;
2. publishes the self-contained `win-x64` app;
3. compiles the Inno Setup installer;
4. Authenticode-signs and verifies the installer;
5. signs `latest.json` and places both files under the Server release directory.

Use `-AllowUnsignedInstaller` only for local testing. Manifest signing is always
required.

In production, point `AppUpdates:ReleaseDirectory` at the deployed release
directory (or deploy the generated `Releases` folder with the Server). The
desktop client never receives the private manifest key; it contains only the
derived public key.
