# Packaging

`build-deb.scs` builds the binary Debian package `mailbell_<version>-1_amd64.deb`
under `artifacts/` from the pinned Native AOT publish. `debian/` holds the
policy files for a future signed source package; the binary build uses the same
dependency list, desktop entry, icon, man page, copyright and changelog.

The package installs no daemon, no D-Bus service, no polkit action and no
postinst script. Notifications use the session bus, so `libnotify-bin` is not a
dependency.
