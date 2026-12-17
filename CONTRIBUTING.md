# Contributing

Mailbell follows the house workflow: a plan, one card, one concern, the gate,
then a fresh review bound to the revision. Before sending a change:

```sh
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
dotnet build Mailbell.slnx -c Release
dotnet test  Mailbell.slnx -c Release --no-build
scripts run tools/scripts/binaries/gate.scs
```

Add a test in the same change as the behaviour. A code file carries only its
SPDX header; a reason lives in the commit body or a test name. Never weaken a check to
pass; fix the cause. The documentation is CC BY-SA 4.0, the product
GPL-3.0-or-later.
