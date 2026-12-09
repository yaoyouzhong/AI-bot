# Standard macOS app resource lookup repair

The signed app places SwiftPM resources in `Contents/Resources`, while SwiftPM's
generated executable accessor searches the app root and the original build tree.
Resolve resources explicitly in the standard app before consulting that accessor.
Command-line development builds keep SwiftPM lookup. A packaged app must never
fall back to a build tree or follow a resource-bundle link outside the app.

This changes no visible wording, layout, settings, signing, or permissions. Both
UI language tables and the device-preview ASCII font use the same resolver.
Validation covers the real release executable in a relocated standard `.app`,
Chinese/English lookup, the preview font, and missing/linked-resource rejection.
Normal signed launch remains a targeted native acceptance item; unsigned probe
results do not replace strict signing or installed-app acceptance.

The same executable probe is part of the regular macOS CI job after its existing
Release build. It reuses that output without signing, installation, service startup,
or another compilation, and retains the four-case resource receipt. This protects
future candidates as well as the current repair branch. The public firmware job
builds ESP8266 only; TAB5 build and physical-display evidence remain separate.
