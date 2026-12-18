# Fork it

Mail Bell is a personal project and does not accept external contributions:
unsolicited pull requests or patches may be closed without review, and no
support contract, service level or warranty, express or implied, is provided
beyond the licence.

A fork is the supported way to build on this work. The licence is
`GPL-3.0-or-later`: you may use, study, change and redistribute your fork,
keep the notices, and publish the source of what you distribute.

If you build from a fork:

```sh
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
tools/scripts/binaries/core-dependency.scs
dotnet build Mailbell.slnx -c Release
dotnet test  Mailbell.slnx -c Release --no-build
scripts run  tools/scripts/binaries/gate.scs
```

A security problem follows [`SECURITY.md`](SECURITY.md).
