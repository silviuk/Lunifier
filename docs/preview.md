# Trying Lunifier 3

Use [2.2.5](https://github.com/silviuk/Lunifier/releases/tag/v2.2.5) on a desk you rely on. The 3.0 branch is for trying the new interfaces. Close 2.x before testing to avoid competing edge detectors. Preview settings live separately.

## Choose a build

Download the artifacts from a [successful preview run](https://github.com/silviuk/Lunifier/actions/workflows/preview.yml?query=branch%3A3.0) while signed in to GitHub. You can also build from this branch.

| Platform | How to start | What you can try |
| --- | --- | --- |
| Windows x64 | Extract WinUI-x64 and run Lunifier3.exe | WinUI 3, HID++, edge switching and KVM |
| Linux | Extract GNOME.tar.gz, then run `python3 -m lunifier.desk` in the extracted folder | GTK 4 and libadwaita, HID++, edges under X11, KVM |
| Android | Install the debug APK on a test device | Material 3 KVM remote |
| macOS | Build LunifierMac in Xcode. The CI app is unsigned | SwiftUI KVM remote |
| iOS | Build Lunifier in Xcode or install the simulator build on an iPhone simulator | SwiftUI KVM remote |

For Ubuntu 24.04, install `python3-gi python3-hid gir1.2-gtk-4.0 gir1.2-adw-1`. Use your normal account with access to the Logitech hidraw devices. Keep using the channel buttons under Wayland.

## Try a receiver

1. Keep a second way to control the computer handy. Check you can switch back with the physical button first.
2. Select **Logi Bolt** or **Unifying** and choose **Check devices**. Wake any sleeping devices. The app attempts to move all matching, verified devices together.
3. Set **This computer** to the channel you're on. Choose another channel and cancel first. Then confirm only if you're ready to move the keyboard and mouse.
4. Choose one edge and a destination channel. Enable the switch, then hold the pointer at the middle of that edge on the primary display. Turn it back on after each use.

A sent report means the operating system accepted it. Check the actual destination on the other computer. A partial switch is possible. Use the physical buttons to recover. Huawei ScreenHop is discovery only because an earlier experimental write disrupted input.

## Try a TESmart KVM

Use a compatible 8×1 unit on a trusted private network. Enter its IPv4 address, choose an input from 1 to 3, and confirm. The remote sends a six-byte command over unencrypted TCP port 5000. There is no authentication or delivery confirmation. Never expose the port to the internet. [Protocol reference](https://support.tesmart.com/hc/en-us/article_attachments/27710629077401).

Android, iOS and macOS currently need the KVM. They cannot control a Logitech receiver attached to a different computer. The new apps don't include 2.x clipboard sync, cursor sync, tray controls or global shortcuts.

## Build and check

See [preview.yml](../.github/workflows/preview.yml) for tool versions and commands. The Windows project is `src/windows/Desk`. Use `--smoke` for offline checks. The Linux entry point is in `src/linux/lunifier-adwaita`. Run desktop_smoke.py with a temporary XDG_CONFIG_HOME. For Apple builds run `xcodegen generate` in src/apple. The Android Gradle project lives in src/android.

The automated tests use simulated receiver replies and packet checks. For hardware feedback, include the model, OS, connection, source and destination channels, and whether both devices arrived. Leave out serial numbers, IP addresses and Bluetooth identifiers.
