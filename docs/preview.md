# Lunifier 3 previews

Move the pointer to a screen edge and Lunifier asks your mouse and keyboard to change Easy-Switch channels. Each computer works independently. There’s no login, server, shared network or extra switch box. You need a compatible device that supports changing channels from software.

## Set up two computers

1. Pair the mouse and keyboard with each computer on matching channels. For example, use channel 1 on your laptop and channel 2 on your desktop. Try the physical buttons first so you know how to get back.
2. On the laptop, set **This computer** to 1. Choose **Check devices**. Wake sleeping devices if needed.
3. In **Screen edges**, assign the right edge to channel 2 and turn on edge switching. Leave Bluetooth sync off.
4. On the desktop, choose channel 2 for **This computer** and map its left edge to channel 1. Run Lunifier there if you want to switch back using an edge. You can always use the physical channel button instead.

New setups rearm after the pointer returns. Turn off **Rearm after the pointer returns** for a single switch. Upgrades keep your previous setting. Move the pointer away from the edge when you return. The movement guard and cooldown help avoid bouncing straight back. For extra protection, require two touches and move off the edge between them.

**Preview active edges** shows which part of each display responds. You can change the active area, delay and cooldown. Check your layout again after rearranging screens. Manual switches ask for confirmation by default. Turn off **Confirm manual switches** in Settings if you want to switch immediately. Cancelling leaves edge switching as it was.

Give your computers short names under **Settings → Channel names**. In **Screen edges**, select the display and choose a destination above, below or beside the monitor symbol. After a display change, wake or unlock, check the layout and turn edge switching back on if it paused.

## Linux Preview 14 · Windows and macOS Preview 13

[Builds and checks for all three desktops](https://github.com/silviuk/Lunifier/actions/runs/52846923769). Each download appears after its job builds. Choose **Windows-Setup** or **WinUI-x64**, **GNOME**, or **apple-preview**. On Ubuntu, use `sudo apt install ./Lunifier-3-preview14-standard.deb` from the download folder so dependencies install too. The nosync package omits the optional sync page.

### GNOME Wayland

Both Ubuntu packages include a small GNOME Shell extension. Sign out and back in after installing, then enable **Lunifier** in Extensions or run `gnome-extensions enable lunifier@silviuk.github.io`. Open `lunifier3`, choose an edge and try **Preview active edges**. You can also enable Ctrl+Alt+1, 2 and 3. If you use the tarball, install the separate extension ZIP first with `gnome-extensions install lunifier@silviuk.github.io.zip`.

If you want edges ready at sign-in, choose **Launch at sign-in** and **Enable configured edges on launch**. Lunifier waits up to ten seconds for the extension. If you enable the extension later or change displays, check your layout and turn edges on again.

To share clipboard text, install the standard package and make sure GNOME has loaded version 14 of the extension. You can check with `gnome-extensions info lunifier@silviuk.github.io`. If you installed an earlier ZIP in your home folder, update it with `gnome-extensions install --force lunifier@silviuk.github.io.zip` and sign out and back in.

Connect the computers under **Bluetooth sync**, then turn on **Share plain text after switching** on both. Choose **Allow** in GNOME only when you just requested sharing. You can cancel and still switch devices and align the pointer. The extension skips oversized text and clipboard formats marked as sensitive. Some password managers copy ordinary text, so turn sharing off before copying secrets.

We tested GNOME Shell 46 in a virtual Wayland session. Later GNOME versions still need checks. Without the extension or on another Wayland desktop, use the channel buttons. X11 works without the extension.

## Earlier previews

GitHub Actions downloads require a GitHub sign-in. Close older versions before running the preview. [2.2.5](https://github.com/silviuk/Lunifier/releases/tag/v2.2.5) is still the stable release.

- [Windows x64 Preview 7](https://github.com/silviuk/Lunifier/actions/runs/51835433279) · Run Windows-Setup or extract WinUI-x64 and open Lunifier3.exe. Setup downloads .NET 10 Desktop Runtime if it’s missing. Use the portable build for offline installation.
- [Linux](https://github.com/silviuk/Lunifier/actions/runs/50994339716) · Install one Debian package and run `lunifier3`. On Ubuntu 24.04, you can also extract GNOME.tar.gz and run `python3 -m lunifier.desk` with `python3-gi python3-hid gir1.2-gtk-4.0 gir1.2-adw-1`. Edge detection and global shortcuts need X11. Use channel buttons on Wayland.
- [macOS Preview 9 build](https://github.com/silviuk/Lunifier/actions/runs/52829501907) · Once the build succeeds, download **apple-preview** and extract Mac.zip. [Preview 5](https://github.com/silviuk/Lunifier/actions/runs/50994339716) is the older build. The app is unsigned. **Paired mouse or keyboard** checks for a compatible Logitech control interface on directly paired devices. This is experimental. You can also select an existing Bolt or Unifying receiver. macOS may ask for Input Monitoring.

## Using the Mac sidebar

Choose **Dashboard → This Mac** to set your local channel. Open **Screen Edges** to pick a display, assign an edge and preview it. If you use a Bluetooth mouse and a keyboard on an existing receiver, choose **All supported Logitech devices** under **Connection**. Check devices first. Use one receiver at a time.

Closing the window keeps Lunifier in the menu bar. Click its display icon to reopen the window, switch channels, start or stop edge switching, disconnect sync or quit. In **Settings → Startup**, choose whether Lunifier opens at login, starts in the menu bar or enables configured edges at launch. Sleep, locking and display changes pause switching and disconnect sync. Review your layout before starting again.

Use the **Channels** menu or press Control–Option–1, 2 or 3 while Lunifier is active. To use the shortcuts from another app, turn on **Global shortcuts** in **Settings**. You can rename channels and choose an appearance there too. Open **Diagnostics** to read or copy the session log.

## Optional extras

To import your 2.x layout and timing, open **Settings → Startup** on Windows or **Settings → Startup** on Linux. Review the local channel and edge assignments before enabling them. The preview stores its settings separately.

**Bluetooth sync** is optional on Windows, macOS, Linux X11 and GNOME Wayland with the extension. Pairing your mouse or keyboard with each computer is separate from pairing the computers with each other. Only pair the computers if you want pointer position or clipboard text to follow a switch.

Enter the other computer’s Bluetooth address and channel on both sides. Use the same port on each, normally 5. Turn sync on, choose what to share and keep moving the mouse after switching. The local switch runs first. Sync waits for movement at the destination before transferring data. On arrival, the pointer stays on the display where you moved it. Manual switches leave it in place.

For a Mac, turn on **Listen for a Mac** on the Windows or Linux computer and start sync there first. On the Mac, open **Bluetooth Sync** and turn on **Connect over Bluetooth**. Once connected, either computer can send a handoff. If an established connection drops, the Mac tries to reconnect after 3, 6 and 12 seconds. Turn text sharing back on yourself if you want to share it again. Two Macs can’t connect to each other in this preview.

Text sharing turns off when you disconnect or quit. It accepts plain text up to 4,096 UTF-16 code units and can include passwords. Use it only with a trusted computer. To hide sync entirely, use `--no-btsync`, the Windows setup option or the Linux nosync package.

## Testing limits

A successful local request means the operating system accepted the command. It cannot confirm which physical devices arrived. The automated tests use simulated replies and do not move real input devices. Physical channel changes, mixed-display layouts and optional Bluetooth sync still need testing on real desks.
