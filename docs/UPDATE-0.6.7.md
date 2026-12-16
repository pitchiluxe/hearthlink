# HearthLink 0.6.7

Copies no longer replace same-named files without asking. Since 0.4.1, a file with the same name at the destination was replaced silently, in both directions.

**Settings → General → When a copied file already exists** offers:

- **Ask me each time** (default, for new and existing profiles). A dialog names the file and shows both sizes, with **Keep both**, **Replace**, **Skip** and **Cancel transfer**. **Keep both** is the default button because it loses nothing. Tick **Do this for every same-named file in this transfer** to answer once for a whole folder copy.
- **Keep both**: the new copy is saved as `name (2).ext`, `name (3).ext`… as Windows names copies.
- **Skip**: the existing file is kept and the copy moves on.
- **Replace**: the earlier behaviour.

This applies to Send files, files dragged onto the remote screen, the File transfer window and the AI helper's plans. Folders still merge into an existing folder of the same name; their files follow the setting. When the transfer finishes, the strip says how many files were skipped or saved as numbered copies.

The choice is read when a transfer starts. Changing it mid-copy doesn't affect a running transfer.

## Compatibility

- **Getting files** from the other PC: decided entirely on this PC, so it works with any host version.
- **Sending files** to the other PC: the host decides when it writes, so the host needs 0.6.7. A 0.6.7 host advertises this in its session reply. If the other PC is older, it can only replace. HearthLink then warns before sending and suggests updating that PC; declining sends nothing.
- An older controller sending to a 0.6.7 host gets the old replace behaviour, since it sends no choice.

The receive path writes through a temp file and verifies SHA-256 as before. With Skip or Keep both, a file that appears at the destination during the copy is never overwritten; that copy fails instead.

## Verification

13 new checks cover:

- Skip, Keep both and Ask for both directions.
- Sizes shown in the question.
- No question when there's no conflict.
- One "for all" answer covering a folder copy.
- **Cancel transfer** replacing nothing.
- The older-host warning.
- Numbered-name selection and protocol compatibility.

The core suite passed 140 checks and the Windows suite 161. The dialog was rendered and checked as an image. Not tested: a real two-PC session or the relay.
