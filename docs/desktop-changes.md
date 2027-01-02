# Desktop changes

## Windows fixes in RC12

**Automatic** sends the same channel request to every responding, compatible Logitech device. If two Bluetooth devices share a name, Windows now checks them separately. When a keyboard wakes up late, Lunifier checks its slot again before giving up. It avoids resending a switch that was already requested.

If your mouse switches alone, check **This computer** on each dashboard and make sure the keyboard uses matching channel numbers. Under **Diagnostics**, look for the channel event and the result for each device. “Sent” means the command went out. Lunifier can’t verify arrival on another computer.

The diagram and screen edges now follow your Windows accent. Labels use a lighter or darker shade for contrast.

## Thumb button in RC11

Choose **Settings → Thumb button** to switch your mouse and keyboard together. Choose the same pair on each computer, or **1 → 2 → 3 → 1** for three computers. Set **This computer** to the channel you use here. Lunifier leaves the button alone if this computer is outside the cycle. Choose **Off** to stop listening.

Click and release the gesture button under your thumb. On the M720, it’s in the thumb rest. The numbered Easy-Switch button still works as usual. The gesture button works independently of edge switching and Follow Easy-Switch. It requests a local switch immediately, without a confirmation dialog or clipboard transfer.

Use matching channel numbers on the mouse and keyboard. Choose Automatic to include both receiver and Bluetooth devices. On Linux use a built-in connection. On macOS choose all slots when using a receiver. If another utility already handles the gesture, it may also run its action. Lunifier listens for the physical gesture control and requests temporary reporting only when necessary. It leaves existing assignments in place.

## What changed in RC10

Press **2** on a supported keyboard and your mouse can follow it to computer 2. Use matching channels on both devices, set **This computer** and turn on **Follow Easy-Switch** under Devices on each computer. It starts off. Use Automatic to include both paired and receiver devices. On Linux, select a built-in connection instead of Solaar. On Mac, use all receiver slots.

The device must send a channel announcement or a supported key press before disconnecting. Some mice can follow a keyboard even though their own channel button sends no notification. Wake your devices and give Lunifier a few seconds to detect them. A physical switch works independently of edge switching and sends no clipboard or pointer data. Lunifier skips the device that sent the event.

Lunifier ignores edges while you drag. To require a key, choose **Hold at the edge** and press it before you reach the edge. Keep it down through the delay. If you drop a file at the edge or release the key early, move away and try again. GNOME Wayland needs extension version 17.

The dashboard now shows the channel reported by each device, when available. Closing the window keeps the app in the tray when the desktop has one. Look for the new Lunifier icon there.

### Implementation notes

The independent MIT implementation uses local HID++ reports. Protocol references include [CHANGE_HOST](https://openlogi.org/hidpp/features/x1814-change-host), [special key reporting](https://openlogi.org/hidpp/features/x1b04-special-keys-mse-buttons) and the [Logitech control ID list](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/special_keys.py). Lunifier requests temporary reporting only for supported host keys, leaves normal key actions intact and tries to undo its own subscriptions when stopped. A disconnected device may be unreachable. Lunifier never uses a network connection for switching.

## What changed in RC9

If your keyboard wakes up just as you switch, Lunifier checks the remaining slots on the same receiver. If only some devices respond, the warning stays visible and Lunifier skips Bluetooth sync for that switch. A Mac keeps trying the other devices when one fails. It supports one matching USB receiver at a time.

Moving the Windows app between screens with different scaling no longer pauses switching. A real display change still pauses it. On GNOME, update the Shell extension to version 16 to see your accent color on the screen edges.

When importing a 2.x layout on Windows or Linux, you can reconnect a missing display later. Select an empty display under **Screen edges**, apply the saved layout and review it before turning switching on. Edges that point back to this computer stay inactive. You can clear them without losing your other assignments.

## Getting started

Set **This computer** on the dashboard. Under **Screen edges**, pick another channel beside the display preview. Turn on **Edge switching** from the dashboard or tray. Switching works offline. A channel name belongs to one installation and labels the dashboard, tray and destination menus. The **Channel** badge shows the Easy-Switch channel the device reports. If a device doesn’t report its channel, Lunifier leaves the badge out. A receiver slot in Diagnostics identifies a paired device. Two devices in different slots can both be on channel 1.

When a tray is available, closing the window leaves switching and shortcuts running. Click the tray icon or launch Lunifier again to reopen it. Choose **Quit Lunifier** to stop it. On GNOME without a tray host, closing the window quits the app.

## Optional Bluetooth sync

Pair the computers in system settings. Set different channels. Press **Find computers** on both within 30 seconds. Wait until each sees the other, then select the matching computers and enable sync on both. Leave clipboard sharing off unless you trust the destination. A Mac can connect to Windows or Linux. Two Macs cannot initiate a link with each other.

Discovery broadcasts a short Bluetooth LE message for up to 30 seconds. Nearby observers can see the channel, connection role, port, a random value and a short digest derived from the Bluetooth address. The digest helps match the OS pairing list and does not authenticate the computer. Choose the intended peer before turning on sync. Neither the computer name nor clipboard contents are sent in the advertisement.

If Bluetooth LE advertising is unavailable, use **Manual setup**. Enter each computer’s Bluetooth address on the other computer and choose one port on both. For a Mac, enable **Other computer is a Mac** on Windows or Linux and start sync there first.

## Windows setup

When 2.x is installed, keep the suggested **Lunifier 3** folder. The two versions have separate settings and launch entries. Enable edges, Bluetooth sync and shortcuts in only one version at a time to avoid conflicts. Existing RC5–RC7 installations retain their previous installation identity.

## Device marks

[Logi Bolt](https://logiwebconnect.com/assets/svg/logo-bolt.svg) and [Unifying](https://logiwebconnect.com/assets/svg/logo-unifying.svg) artwork comes from Logitech. Bluetooth is a mark of Bluetooth SIG. The marks identify device connections and belong to their respective owners.
