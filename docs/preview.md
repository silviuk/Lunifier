# Trying Lunifier 3 · Preview 2

Use [2.2.5](https://github.com/silviuk/Lunifier/releases/tag/v2.2.5) on a desk you rely on. The 3.0 branch is for trying the new interfaces. Close 2.x before testing to avoid competing edge detectors. Preview settings live separately.

## Choose a build

While signed in to GitHub, download [Windows and GNOME builds](https://github.com/silviuk/Lunifier/actions/runs/50737297524) or [Android and Apple builds](https://github.com/silviuk/Lunifier/actions/runs/50736399417). You can also build from this branch.

| Platform | How to start | What you can try |
| --- | --- | --- |
| Windows x64 | Extract WinUI-x64 and run Lunifier3.exe | WinUI 3, HID++, edge switching and KVM |
| Linux | Extract GNOME.tar.gz, then run `python3 -m lunifier.desk` in the extracted folder | GTK 4 and libadwaita, HID++, edges under X11, KVM |
| Android | Install the debug APK on a test device | Material 3, USB receiver and KVM |
| macOS | Build LunifierMac in Xcode. The CI app is unsigned | SwiftUI, USB receiver and KVM |
| iOS | Build Lunifier in Xcode or install the simulator build on an iPhone simulator | SwiftUI, Handoff request and KVM |

For Ubuntu 24.04, install `python3-gi python3-hid gir1.2-gtk-4.0 gir1.2-adw-1`. For shortcuts and text transfer, add `python3-xlib xclip`. For monitor inputs, install `ddcutil`. Use your normal account with access to the Logitech hidraw devices. Keep using the channel buttons under Wayland.

## Try a receiver

1. Keep a second way to control the computer handy. Check you can switch back with the physical button first.
2. Select **Logi Bolt** or **Unifying** and choose **Check devices**. Wake any sleeping devices. The app attempts to move all matching, verified devices together.
3. Set **This computer** to the channel you're on. Choose another channel and cancel first. Then confirm only if you're ready to move the keyboard and mouse.
4. Choose one edge and a destination channel. Enable the switch, then hold the pointer at the middle of that edge on the primary display. Turn it back on after each use or enable automatic rearming.

A sent report means the operating system accepted it. Check the actual destination on the other computer. A partial switch is possible. Use the physical buttons to recover. Huawei ScreenHop is discovery only because an earlier experimental write disrupted input.

## Try a TESmart KVM

Use a compatible 8×1 unit on a trusted private network. Enter its IPv4 address, choose an input from 1 to 3, and confirm. The remote sends a six-byte command over unencrypted TCP port 5000. There is no authentication or delivery confirmation. Never expose the port to the internet. [Protocol reference](https://support.tesmart.com/hc/en-us/article_attachments/27710629077401).

## Shortcuts and automatic switching

On Windows and Linux X11, enable **Global shortcuts** for Ctrl+Alt+1, 2 or 3. A shortcut opens the same confirmation as the channel button. Windows puts an icon in the notification area. GNOME needs a StatusNotifier or AppIndicator extension. If the desktop hasn't registered the icon, Lunifier keeps the window visible.

The edge switch starts off. **Rearm after the pointer returns** keeps it active after successful sends. The guard waits for movement of more than 50 pixels from the exit point or a Bluetooth return, then applies a cooldown. A failed or partial send disarms it. Use the channel buttons under Wayland.

## Bluetooth handoff on Windows and Linux X11

1. Pair the two computers in system Bluetooth settings. Close 2.x and choose the matching Logitech connection on each.
2. Select **Show this computer’s Bluetooth address**. Enter that address on the other computer. Set each computer’s local and remote channels to match the physical pairing.
3. Enable **Align cursor over Bluetooth** on both. The lower channel listens on RFCOMM port 5. The higher channel connects. Check for **Connected** on both before testing.
4. Switch at an edge and keep moving the mouse on arrival. Within two seconds, motion on the destination lets Lunifier place the cursor at the opposite edge. A manual switch leaves the cursor in place.

Text sharing is optional on both computers and resets on exit. Use a harmless test string first. Only plain text up to 4,096 characters is eligible. A different mouse or touchpad can also produce movement. The check cannot identify which device moved. Keep text sharing off when copying passwords or sensitive data.

## Android, Mac and iPhone

On Android with USB host support, connect a single Bolt or Unifying receiver. Select **Logitech USB**, then **Check devices**. If Android prompts, allow access and check again. A receiver reserved by Android may be unavailable. Lunifier leaves the system driver attached.

On a Mac, select **Logitech USB** and check the receiver. macOS may require Input Monitoring permission. Both USB implementations check slots 1–6 for a matching Change Host reply before sending a switch command. They are experimental and still need physical testing.

On iPhone, choose **Handoff to Mac**, select a channel and continue the activity on the Mac. Review the channel there before confirming. This requires compatible signed builds on both devices, the same Apple developer team and Apple account, and Handoff enabled. The simulator build can show the UI but cannot validate that workflow. Direct Logitech control on iOS is unavailable.

## Switching a monitor input

**Monitor input** uses DDC/CI on the Windows primary display or Linux ddcutil display 1. Check the target display and its physical controls first. Choose DisplayPort 1, HDMI 1 or HDMI 2. Lunifier checks the monitor’s advertised input list before requesting the change. Monitors can report incorrect capabilities. A disconnected input can leave the display blank. Use the monitor buttons to switch back. USB devices only follow on monitors configured to switch their USB ports with the video source.

## Build and check

See [preview.yml](../.github/workflows/preview.yml) for tool versions and commands. The Windows project is `src/windows/Desk`. Use `--smoke` for offline checks. The Linux entry point is in `src/linux/lunifier-adwaita`. Run desktop_smoke.py with a temporary XDG_CONFIG_HOME. For Apple builds run `xcodegen generate` in src/apple. The Android Gradle project lives in src/android.

The automated tests use simulated receiver replies and packet checks. For hardware feedback, include the model, OS, connection, source and destination channels, and whether both devices arrived. Leave out serial numbers, IP addresses and Bluetooth identifiers.
