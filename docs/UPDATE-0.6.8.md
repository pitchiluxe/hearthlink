# HearthLink 0.6.8

Clicks that the other PC ignores are now explained, and the host can run as administrator so they stop being ignored.

## Why clicks did nothing

Windows stops a normal program from sending input to a program running as administrator (Task Manager, installers, an admin Command Prompt, Registry Editor). It drops that input without an error, so a session looked broken: the picture moved, but clicks and typing in those windows did nothing. The lock screen and UAC prompts refuse input from every app.

## Blocked-input banner

When you click, type or turn the wheel, the host now checks where that input goes. If Windows will drop it, the viewer shows a banner over the picture:

- **Administrator window**: names the window and says to turn on **Run HearthLink as administrator** on that PC, or use another window.
- **Lock screen or UAC prompt**: says someone at that PC has to answer it.

The same reason is reported at most once every 4 seconds; a new reason shows at once. Click the banner to dismiss it; otherwise it goes after 9 seconds. It floats over the picture, so the image never moves under the pointer. Pointer moves and releases are never checked, so dragging costs nothing extra.

## Run HearthLink as administrator

New in **Access & security** on the PC being controlled:

- Turning it on restarts HearthLink with administrator rights after a Windows permission (UAC) prompt. The other PC cannot answer that prompt, so only someone at this PC can turn it on. Open remote sessions end; the other PC can reconnect once HearthLink is back.
- After sign-in, HearthLink starts as administrator through a Task Scheduler entry, "HearthLink (administrator)", for this Windows account only, with no prompt. Started any other way (a shortcut, an update), it asks Windows once; if the prompt is declined, it runs without administrator rights and the setting says so.
- A Windows account that isn't an administrator is told why the option can't be turned on. HearthLink doesn't ask for another account's password, because it would then run as that account.
- Turning it off removes the Task Scheduler entry; HearthLink keeps administrator rights until it next starts.
- Uninstalling removes the Task Scheduler entry.

Lock screens and UAC prompts still need someone at the PC: no app can control them.

## Compatibility

Both PCs need 0.6.8 for the banner. The controller asks for blocked-input notices in its session request, and only a 0.6.8 host sends them, so older PCs on either side behave as before.

## Verification

- Core suite: 153 checks, 13 new, covering which input is checked, window-title cleaning, the messages, notice spacing and the Task Scheduler entry.
- Windows suite: 170 checks, 9 new, covering the banner (shown over the picture, dismissed by a click, unknown reasons ignored without ending the session, video continuing) and the new setting.
- On a real PC, HearthLink read the integrity level of processes running as administrator without administrator rights itself.

Not tested: accepting the UAC prompt and restarting, creating the Task Scheduler entry, and a real two-PC session.
