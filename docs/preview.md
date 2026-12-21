# Trying Lunifier 3 · Preview builds

Use [2.2.5](https://github.com/silviuk/Lunifier/releases/tag/v2.2.5) on a desk you rely on. The 3.0 branch is for trying the new interfaces. Close 2.x before testing to avoid competing edge detectors. Preview settings live separately.

## Choose a build

Windows and Linux are on Preview 3. Android, macOS and iOS are on Preview 4.

While signed in to GitHub, download [Windows](https://github.com/silviuk/Lunifier/actions/runs/50750937753), [GNOME](https://github.com/silviuk/Lunifier/actions/runs/50751291511), [Android](https://github.com/silviuk/Lunifier/actions/runs/50754528365) or [Apple builds](https://github.com/silviuk/Lunifier/actions/runs/50754730154). You can also build from this branch.

| Platform | How to start | What you can try |
| --- | --- | --- |
| Windows x64 | Run Windows-Setup or extract WinUI-x64 and run Lunifier3.exe | WinUI 3, HID++, edge switching and KVM |
| Linux | Install one .deb and start lunifier3, or extract GNOME.tar.gz, then run `python3 -m lunifier.desk` in the extracted folder | GTK 4 and libadwaita, HID++, edges under X11, KVM |
| Android | Install the debug APK on a test device | Material 3, USB receiver and KVM |
| macOS | Build LunifierMac in Xcode. The CI app is unsigned | SwiftUI, USB receiver, display edges, menu bar and KVM |
| iOS | Build Lunifier in Xcode or install the simulator build on an iPhone simulator | SwiftUI, Handoff, Shortcuts and KVM |

For Ubuntu 24.04, install `python3-gi python3-hid gir1.2-gtk-4.0 gir1.2-adw-1`. For shortcuts and text transfer, add `python3-xlib xclip`. For monitor inputs, install `ddcutil`. Use your normal account with access to the Logitech hidraw devices. Keep using the channel buttons under Wayland.

## Moving from 2.2.5

The Windows installer has its own folder and uninstaller. It downloads the Microsoft .NET 10 desktop runtime if needed. The portable ZIP includes the runtime. The unsigned MSIX is a packaging check only. On Ubuntu 24.04, run `sudo apt install ./Lunifier-3-preview3-standard.deb` from the directory containing the package. Reconnect your receiver if your session hasn't picked up the new access rules.

To leave Bluetooth handoff out of the interface, select **Disable Bluetooth sync** in setup or install the **nosync** Debian variant. The variants replace each other. You can also launch either desktop app with `--no-btsync`. The code is still bundled. You can still switch a mouse paired directly over Bluetooth.

Choose **Startup → Import 2.x layout and timing** under Settings on Linux or in the Windows main window. This replaces the preview's display assignments, local channel, computer name, timing, pointer preference and Bluetooth port. It leaves 2.x settings alone. The Store's private app data may be out of reach. If import fails, set the edges by hand. Check your displays after docking or rearranging screens. The layout uses the order reported by the OS.

Select **Preview active edges** to see where to aim. You can adjust the central area, delay and cooldown separately. With **Require two separate touches**, move away before returning to the same edge. An edge pointed at this computer prevents activation. Start at sign-in, start hidden and resume edge switching are independent choices. Before moving a portable folder, turn off launch at sign-in.

Choose **Bluetooth only** or **USB receivers only** to avoid switching both types. On Linux, select **Solaar** explicitly if you use it. The direct backend skips devices that fail verification. It won't silently retry through a different backend. Check **Diagnostics** for recent messages and remove identifiers before sharing logs.

## What's left to check

This preview hasn't been signed or submitted to the Store or WinGet. The Windows and Linux automated checks cover settings, protocol parsing, simulated switching, both themes and Windows setup. They can't tell us whether a real receiver moved both devices, how two different Bluetooth adapters handle the connection, or how the border overlay lines up on mixed-DPI displays. GNOME tray integration needs a live desktop with StatusNotifier support. Keep the physical channel buttons within reach.

## Try a receiver

1. Keep a second way to control the computer handy. Check you can switch back with the physical button first.
2. Select **Logi Bolt** or **Unifying** and choose **Check devices**. Wake any sleeping devices. The app attempts to move all matching, verified devices together.
3. Set **This computer** to the channel you're on. Choose another channel and cancel first. Then confirm only if you're ready to move the keyboard and mouse.
4. Choose one edge and a destination channel. Enable the switch, then hold the pointer at the middle of that edge on the selected display. Turn it back on after each use or enable automatic rearming.

A sent report means the operating system accepted it. Check the actual destination on the other computer. A partial switch is possible. Use the physical buttons to recover. Huawei ScreenHop is discovery only because an earlier experimental write disrupted input.

## Try a TESmart KVM

Use a compatible 8×1 unit on a trusted private network. Enter its IPv4 address, choose an input from 1 to 3, and confirm. The remote sends a six-byte command over unencrypted TCP port 5000. There is no authentication or delivery confirmation. Never expose the port to the internet. [Protocol reference](https://support.tesmart.com/hc/en-us/article_attachments/27710629077401).

## Shortcuts and automatic switching

On Windows and Linux X11, enable **Global shortcuts** for Ctrl+Alt+1, 2 or 3. A shortcut opens the same confirmation as the channel button. Windows puts an icon in the notification area. GNOME needs a StatusNotifier or AppIndicator extension. If the desktop hasn't registered the icon, Lunifier keeps the window visible.

The edge switch starts off unless you opt into restoring it at launch. **Rearm after the pointer returns** keeps it active after successful sends. The guard waits for movement of more than 50 pixels from the exit point or a Bluetooth return, then applies a cooldown. A failed or partial send disarms it. Use the channel buttons under Wayland.

## Bluetooth handoff on Windows and Linux X11

1. Pair the two computers in system Bluetooth settings. Close 2.x and choose the matching Logitech connection on each.
2. Choose **Share address for 60 seconds** on one computer and **Find nearby computers** on the other. On Linux, discovery needs BlueZ and python3-bleak. Nearby devices can see your address, port and a shortened name during sharing. Select a result and verify the address against the system settings. You can also use **Show this computer’s Bluetooth address** and enter it manually. Repeat on the other computer. Set each computer’s local and remote channels to match the physical pairing.
3. Enable **Connect over Bluetooth** on both. Use **Move pointer on arrival** for cursor alignment. The lower channel listens on the selected RFCOMM port (default 5). Both computers must use the same port. The higher channel connects. Check for **Connected** on both before testing.
4. Switch at an edge and keep moving the mouse on arrival. Within two seconds, motion on the destination lets Lunifier place the cursor at the opposite edge. A manual switch leaves the cursor in place.

Discovery fills in the address and port only. Pairing stays in system settings. Lunifier 3 does not use 2.x's automatic pairing or probe unrelated computers over RFCOMM. Use a 3.x preview on both sides.

Text sharing is optional on both computers and resets on exit. Use a harmless test string first. Only plain text up to 4,096 characters is eligible. A different mouse or touchpad can also produce movement. The check cannot identify which device moved. Keep text sharing off when copying passwords or sensitive data.

## Android, Mac and iPhone · Preview 4

Choose your connection first. For a TESmart KVM, enter its private IPv4 address. Give each channel a short name under **Channel names** or **Names and diagnostics**. The app remembers your choices. A confirmation shows the destination before a manual switch. **Diagnostics** keeps the last 60 status messages in memory. You can turn recording off, copy the log or clear it.

### Android

Use a phone or tablet with USB host support. Connect your receiver and choose **Logitech USB**. Pick Bolt or Unifying if you have both. Only one receiver may match the filter. Choose **Check devices** and accept the USB prompt, then check again. Android may reserve an interface for its own driver. Lunifier leaves it attached.

**This device** disables that destination for USB switching. Leave it unset if you only use the phone as a remote. The receiver slot identifies a mouse or keyboard. The channel identifies the computer it should move to. Selecting a slot limits the request to that device.

Long-press the launcher icon for channel shortcuts, or use Ctrl+Alt+1, 2 or 3 with Lunifier in front. Both paths ask for confirmation. Android has no background edge watcher.

### macOS

Select **Logitech USB** and check the receiver. macOS may ask for Input Monitoring. The same receiver filters and slot selection apply here. Set **This Mac** before assigning edges. Under **Displays and timing**, choose a display, map an edge, then use **Preview active edges**. Settings are saved per display. Switching starts off. Keep the physical buttons handy. Once enabled, touching a configured edge can move your devices without another prompt.

With rearming enabled, move more than 50 points from the exit location to begin the cooldown. Double-touch requires moving away between touches. Closing the window, changing display arrangements or going to sleep disarms the edges. Use the menu bar icon to show Lunifier, request a channel, stop edge switching or quit. Global Control+Option+1, 2 and 3 shortcuts are opt-in. Login registration may require a signed app and approval in System Settings.

### iPhone and iPad

Use TESmart directly or choose **Handoff to Mac**. Select a channel and continue on the Mac within one minute. Check the Mac’s receiver and slot before confirming. Handoff requires compatible signed builds from the same Apple developer team, the same Apple account and Handoff enabled. With a hardware keyboard, try Control+Option+1, 2 or 3 in the app. In Shortcuts, **Review Lunifier channel** opens the app to review the selected channel.

The iOS download is for Simulator. It cannot verify real Handoff or install on an iPhone. Direct Logitech USB control, system-wide pointer edges and background switching are unavailable in this build. Bluetooth cursor and clipboard handoff between computers remains a Windows and Linux X11 feature.

## Switching a monitor input

**Monitor input** uses DDC/CI on the Windows primary display or Linux ddcutil display 1. Check the target display and its physical controls first. Choose DisplayPort 1, HDMI 1 or HDMI 2. Lunifier checks the monitor’s advertised input list before requesting the change. Monitors can report incorrect capabilities. A disconnected input can leave the display blank. Use the monitor buttons to switch back. USB devices only follow on monitors configured to switch their USB ports with the video source.

## Build and check

See [preview.yml](../.github/workflows/preview.yml) for tool versions and commands. The Windows project is `src/windows/Desk`. Use `--smoke` for offline checks. The Linux entry point is in `src/linux/lunifier-adwaita`. Run desktop_smoke.py with a temporary XDG_CONFIG_HOME. For Apple builds run `xcodegen generate` in src/apple. The Android Gradle project lives in src/android.

The automated tests use simulated receiver replies and packet checks. For hardware feedback, include the model, OS, connection, source and destination channels, and whether both devices arrived. Leave out serial numbers, IP addresses and Bluetooth identifiers.
