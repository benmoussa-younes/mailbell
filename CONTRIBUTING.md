# Contributing

Before sending a change:

```sh
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
dotnet build Mailbell.slnx -c Release
dotnet test  Mailbell.slnx -c Release --no-build
```

Add a test in the same change as the behaviour, and open a pull request with a
short description of the change and how it was checked. Never weaken a check to
pass; fix the cause. The documentation is CC BY-SA 4.0, the product
GPL-3.0-or-later.
