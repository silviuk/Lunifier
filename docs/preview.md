# Lunifier 3.0 RC12 for Windows and Linux

Move the pointer to a screen edge and Lunifier asks your mouse and keyboard to change Easy-Switch channels. Each computer works independently. There’s no login, server, shared network or extra switch box. You need a compatible device that supports changing channels from software.

The dashboard refreshes while visible. Expand **Connection** to override automatic detection or **Advanced timing** to change the cooldown and double-touch settings.

To switch both devices with a supported mouse, choose **Settings → Thumb button**. Pick the same channel pair or three-channel cycle on each computer. Set **This computer** on each dashboard. Click and release the gesture button under your thumb. If you also use a mouse utility, it may run its own gesture.

To switch your mouse with your keyboard, turn on **Follow Easy-Switch** under Devices. This needs a keyboard that reports channel changes. Edges ignore drags automatically. For extra protection, choose a key under **Hold at the edge**. On GNOME Wayland, update the extension to version 17 before turning edges on.

RC12 looks for devices while you hold the pointer at an edge. Your delay still controls when Lunifier sends the switch command. Devices on separate connections can switch together. Devices on the same receiver switch in sequence.

[Read what changed in RC12](desktop-changes.md), including how to recover a layout imported while your laptop was undocked.

## Set up two computers

1. Pair the mouse and keyboard with each computer on matching channels. For example, use channel 1 on your laptop and channel 2 on your desktop. Try the physical buttons first so you know how to get back.
2. On the laptop, set **This computer** to 1. Wake your devices. The dashboard checks them automatically.
3. On the dashboard, open **Set up your first edge**, choose Right and channel 2, then review the preview. Return to the dashboard to turn on edge switching. Leave Bluetooth sync off.
4. On the desktop, choose channel 2 for **This computer** and map its left edge to channel 1. Run Lunifier there if you want to switch back using an edge. You can always use the physical channel button instead.

New setups rearm after the pointer returns. With rearming on, a sleeping or unresponsive device no longer turns off edge switching. Check the dashboard for individual device results. Turn off **Rearm after the pointer returns** for a single switch. Upgrades keep your previous setting. Move the pointer away from the edge when you return. The movement guard and cooldown help avoid bouncing straight back. For extra protection, require two touches and move off the edge between them.

Move the slider in **Active area** to see how much of each assigned edge responds. Until you assign a destination, **Preview all four edges** shows a sample on the selected display without enabling switching. Once you assign a destination, the diagram shows just your configured edges. Use **Preview active edges** to show the strips again on your screens. You can change the active area, delay and cooldown. Check your layout again after rearranging screens. Manual switches ask for confirmation by default. Turn off **Confirm manual switches** in Settings if you want to switch immediately. Cancelling leaves edge switching as it was.

Give your computers short names under **Dashboard → Rename channels**. In **Screen edges**, select the display and choose a destination above, below or beside the monitor symbol. After a display change, wake or unlock, check the layout and turn edge switching back on if it paused.

## Install Lunifier

Close any running copy before starting. On Windows, keep the suggested **Lunifier 3** folder to preserve 2.x. Use only one version at a time for edges, shortcuts and Bluetooth sync. Ubuntu packages upgrade in place. The Microsoft Store copy is separate. [2.2.5](https://github.com/silviuk/Lunifier/releases/tag/v2.2.5) remains the stable version.

On your first launch of 3.x, Lunifier reads your 2.x settings and leaves the original file alone. It brings over your channels, display layout, edge timing, connection preferences, computer name and compatible startup and appearance settings. Check the layout before turning on screen edges. Bluetooth sync and clipboard sharing stay off until you enable them.

If you’ve already tried 3.x, RC12 keeps that profile. To bring over the old layout and timing manually, use **Settings → Import 2.x layout and timing**. If the 3.x file is unreadable, Lunifier pauses saving. Close the app and back up the file before repairing it. The default paths are `%LOCALAPPDATA%\Lunifier3\desk.json` on Windows and `~/.config/lunifier3/desk.json` on Linux.

- [**Windows x64 RC12**](https://github.com/silviuk/Lunifier/releases/tag/v3.0.0-rc.12) — Run setup using the same account and install scope as before. If you also installed RC4, uninstall the old **Lunifier 3.0 RC4** entry after checking that RC12 opens. It downloads the .NET 10 Desktop Runtime from Microsoft if needed. For offline use, extract the portable ZIP and open `Lunifier.exe`.
- [**Ubuntu 24.04 and 26.04 RC12**](https://github.com/silviuk/Lunifier/releases/tag/v3.0.0-rc.12) — In the download folder, run `sudo apt install ./Lunifier-3-rc12-standard.deb` and launch `lunifier`. If you want to leave out the sync page, choose the nosync package instead. Install one edition. APT will remove the old preview or the other edition if present.

### GNOME Wayland

Both Ubuntu packages include a small GNOME Shell extension. Sign out and back in after installing, then enable **Lunifier** in Extensions or run `gnome-extensions enable lunifier@silviuk.github.io`. Open `lunifier`, choose an edge and try **Preview active edges**. You can also enable Ctrl+Alt+1, 2 and 3. If you use the tarball, install the separate extension ZIP first with `gnome-extensions install lunifier@silviuk.github.io.zip`.

If you want edges ready at sign-in, choose **Launch at sign-in** and **Enable configured edges on launch**. Lunifier waits up to ten seconds for the extension. If you enable the extension later or change displays, check your layout and turn edges on again.

For edge switching, make sure GNOME has loaded version 17 of the extension. Clipboard sharing requires the standard package. You can check with `gnome-extensions info lunifier@silviuk.github.io`. If you installed an earlier ZIP in your home folder, update it with `gnome-extensions install --force lunifier@silviuk.github.io.zip` and sign out and back in.

Connect the computers under **Bluetooth sync**, then turn on **Share plain text after switching** on both. Choose **Allow** in GNOME only when you just requested sharing. You can cancel and still switch devices and align the pointer. The extension skips oversized text and clipboard formats marked as sensitive. Some password managers copy ordinary text, so turn sharing off before copying secrets.

We tested GNOME Shell 46 and 50.1 with two virtual Wayland displays. Without the extension or on another Wayland desktop, use the channel buttons. X11 works without the extension.

## Optional extras

To import your 2.x layout and timing, use **Settings → Import 2.x layout and timing**. Review the local channel and edge assignments before enabling them. Lunifier 3 stores its settings separately.

**Bluetooth sync** is optional on Windows, Linux X11 and GNOME Wayland with the extension. Pairing your mouse or keyboard with each computer is separate from pairing the computers with each other. Only pair the computers if you want pointer position or clipboard text to follow a switch.

Select **Find computers** on both within 30 seconds. Wait for each computer to see the other, then select each one. If necessary, enter addresses and matching ports under **Manual setup**. Turn sync on, choose what to share and keep moving the mouse after switching. The local switch runs first. Sync waits for movement at the destination before transferring data. On arrival, the pointer stays on the display where you moved it. Manual switches leave it in place.

For details, see [desktop setup and discovery](desktop-changes.md).

Text sharing turns off when you disconnect or quit. It accepts plain text up to 4,096 UTF-16 code units and can include passwords. Use it only with a trusted computer. To hide sync entirely, use `--no-btsync`, the Windows setup option or the Linux nosync package.

## Testing limits

A successful local request means the operating system accepted the command. It cannot confirm which physical devices arrived. The automated tests use simulated replies and do not move real input devices. Physical channel changes, mixed-display layouts and optional Bluetooth sync still need testing on real desks.
