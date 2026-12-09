# Device Center status language delta

The live Device Center still displayed raw bridge-owned connection labels after
switching to English. Localize only an explicit list of static connection states
at the UI boundary, including the firmware placeholder, waiting Wi-Fi connection,
and paired-TAB5 Bluetooth search. Keep underlying service values and diagnostics
unchanged: they also drive connection and authentication logic.

Reuse existing label fonts, colors, widths, wrapping and refresh/switch routes.
Firmware versions, device names/IDs and unknown diagnostic strings remain opaque.
On macOS distinguish a missing firmware value from an actual reported string.
Windows has the same raw-state leak; cover its live labels and tooltips as well.
Verify only these mappings and the actual Device Center status labels, preserving
opaque Chinese, literal placeholders, versions and the current window on switching.
Native screenshots must be reviewed for the new English labels. No device I/O,
pairing, settings writes, other pages, installation or firmware tests are needed.

The live status-only entry point is also included in regular Windows/macOS CI
after the existing native builds, with the three language-switch captures and
receipt retained. It does not launch the normal services or repeat other pages.
