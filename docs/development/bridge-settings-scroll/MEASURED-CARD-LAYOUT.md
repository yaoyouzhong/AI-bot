# Windows measured card layout repair

The native 168-DPI 1180×660 receipt has a 561px bridge viewport. Its two-column
grid starts at y=272 and occupies 348px; About ends at y=611, outside by 50px.
The 425px software description cannot fit a third single-line column, so changing
three other descriptions did not solve the layout constraint. No more text is
shortened in this repair.

For bridge/device action cards, measure the complete title and word-wrapped
description at each candidate column width. Prefer the measured shortest grid
among candidates whose titles fit and descriptions need at most two lines; use
one column as the narrow-width fallback. Assign actual measured row heights and
do not add an inter-row gap after the final row. This allows three readable
columns where that is actually more compact, without forcing them or clipping
descriptions. Keep fonts, colors, actions and the account grid unchanged.

The old shared fitter also reserved a scrollbar gutter even when it was not
needed. That loses 30px at native 168 DPI and can make a second description wrap,
keeping the page stuck in its scrolling layout. Only these measured card pages
evaluate the complete no-scroll width first. They use it only when the measured
whole document fits the no-scroll height; otherwise they retain the gutter and
vertical scrolling. Other callers keep the original fitter behavior.

Device pages may need vertical scrolling for nine actions. Their scroll extent
must include the complete last measured row, including after resize or language
switching. Small windows keep scrolling. Verify full card text bounds and final
card reachability for TAB5 and ESP8266 in both UI languages, preserving opaque
names/firmware and using offline view delegates only. Real 168-DPI bridge checks
remain strict; other-DPI models must not be reported as native field passes.

The Chinese status observation came from the restored 9a3fa79 host. Reuse the
43f6db5 UI-only status projection and extend targeted coverage to online TAB5
and ESP8266 connected/standby labels; do not change service values or Mac code.
