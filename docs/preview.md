# Lunifier 3 previews

Move the pointer to a screen edge and Lunifier asks your mouse and keyboard to change Easy-Switch channels. Each computer works independently. There’s no login, server, shared network or extra switch box. You need a compatible device that supports changing channels from software.

## Set up two computers

1. Pair the mouse and keyboard with each computer on matching channels. For example, use channel 1 on your laptop and channel 2 on your desktop. Try the physical buttons first so you know how to get back.
2. On the laptop, set **This computer** to 1. Choose **Check devices**. Wake sleeping devices if needed.
3. In **Screen edges**, assign the right edge to channel 2 and turn on edge switching. Leave Bluetooth sync off.
4. On the desktop, choose channel 2 for **This computer** and map its left edge to channel 1. Run Lunifier there if you want to switch back using an edge. You can always use the physical channel button instead.

The first switch is one-shot by default. Turn on **Rearm after the pointer returns** for everyday use. Move the pointer away from the edge when you return. The movement guard and cooldown help avoid bouncing straight back. For extra protection, require two touches and move off the edge between them.

**Preview active edges** shows which part of each display responds. You can change the active area, delay and cooldown. Check your layout again after rearranging screens. Manual channel buttons and keyboard shortcuts ask before switching.

## Get the preview

GitHub Actions downloads require a GitHub sign-in. Close older versions before running the preview. [2.2.5](https://github.com/silviuk/Lunifier/releases/tag/v2.2.5) is still the stable release.

- [Windows x64 Preview 7](https://github.com/silviuk/Lunifier/actions/runs/51835433279) · Run Windows-Setup or extract WinUI-x64 and open Lunifier3.exe. Setup downloads .NET 10 Desktop Runtime if it’s missing. Use the portable build for offline installation.
- [Linux](https://github.com/silviuk/Lunifier/actions/runs/50994339716) · Install one Debian package and run `lunifier3`. On Ubuntu 24.04, you can also extract GNOME.tar.gz and run `python3 -m lunifier.desk` with `python3-gi python3-hid gir1.2-gtk-4.0 gir1.2-adw-1`. Edge detection and global shortcuts need X11. Use channel buttons on Wayland.
- [Mac](https://github.com/silviuk/Lunifier/actions/runs/50994339716) · The app is unsigned. **Paired mouse or keyboard** checks for a compatible Logitech control interface on directly paired devices. This is experimental. You can also select an existing Bolt or Unifying receiver. macOS may ask for Input Monitoring.
- [Android Preview 6](https://github.com/silviuk/Lunifier/actions/runs/51045659154) · For a directly paired Logitech mouse or keyboard, choose **Bluetooth → Check devices**. This experimental path requires Android API 37.1 or later and system authorization for [HID access](https://developer.android.com/reference/android/hardware/hid/HidManager). The stock API 37.2 emulator denied access to the normal debug APK. Pairing alone does not grant it. If access is blocked, Lunifier cannot switch a paired device on that system. If you already use a Bolt or Unifying receiver, choose **Logitech USB** instead. Both paths operate locally. No real Bluetooth channel switch has been verified.

There’s no iOS build in this preview. The previous app depended on a remote switch or a second computer. It couldn’t switch a locally paired mouse or keyboard itself.

## Optional extras

To import your 2.x layout and timing, open **Settings → Startup** on Windows or **Startup** on Linux. Review the local channel and edge assignments before enabling them. The preview stores its settings separately.

**Bluetooth sync** is optional on Windows and Linux X11. Pairing your mouse or keyboard with each computer is separate from pairing the computers with each other. Only pair the computers if you want pointer position or clipboard text to follow a switch.

Enter the other computer’s Bluetooth address and channel on both sides. Use the same port on each, normally 5. Turn sync on, choose what to share and keep moving the mouse after switching. The local switch runs first. Sync waits for movement at the destination before transferring data. Manual switches leave the pointer in place.

Text sharing resets when you quit. It accepts plain text up to 4,096 characters and can include passwords. Use it only with a trusted computer. To hide sync entirely, use `--no-btsync`, the Windows setup option or the Linux nosync package.

## Testing limits

A successful local request means the operating system accepted the command. It cannot confirm which physical devices arrived. The automated tests use simulated replies and do not move real input devices. Physical channel changes, mixed-display layouts and optional Bluetooth sync still need testing on real desks.
