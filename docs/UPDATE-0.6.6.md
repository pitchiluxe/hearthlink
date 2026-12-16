# HearthLink 0.6.6

Remote dragging mostly worked but broke at the edges. The viewer dropped pointer moves outside the remote picture (the letterbox bars, or past the window edge). The remote pointer froze there and the button was released in the wrong place.

- A drag now follows the pointer to the nearest edge of the picture while a button is held.
- Dragging a remote window to the top edge (snap or maximize) no longer opens the toolbar.
- The viewer tracks the buttons it pressed. Each press gets exactly one release, and losing mouse capture releases held buttons instead of leaving them stuck.
- The host aims each pointer move at the target pixel's centre, so it can't land one pixel off.
- Mouse Back/Forward buttons and horizontal scrolling reach the remote PC. Older hosts ignore them safely.

Lag reductions:

- The host caches display bounds instead of asking Windows for every screen on each pointer move.
- The viewer paints frames with a lightweight control: no per-frame animation check, no second full-frame copy.
- Each control packet goes out in one write, and fields at their defaults are left out. A pointer move drops from about 170 bytes in two TLS records to about 30 bytes in one. Older versions read the new packets unchanged.
- Repeated identical pointer positions are not sent.
- The computer list checks network PCs in parallel. A malformed reply counts as "not reachable" instead of escaping the refresh timer.

Both PCs should be updated for every improvement. A controller on 0.6.6 still works with a 0.6.5 host, which gets the drag fixes but ignores side buttons and horizontal scrolling.

New regression checks drive the viewer's mouse handlers through a drag that overshoots the window, verify pixel-exact pointer mapping, and confirm compatibility with older peers' packets. See APP-AUDIT-2026-12-16.md for the full audit and feature suggestions.
