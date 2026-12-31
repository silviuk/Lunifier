# Desktop changes in RC8 and RC9

## What changed in RC9

If your keyboard wakes up just as you switch, Lunifier checks the remaining slots on the same receiver. If only some devices respond, the warning stays visible and Lunifier skips Bluetooth sync for that switch. A Mac keeps trying the other devices when one fails. It supports one matching USB receiver at a time.

Moving the Windows app between screens with different scaling no longer pauses switching. A real display change still pauses it. On GNOME, update the Shell extension to version 16 to see your accent color on the screen edges.

When importing a 2.x layout on Windows or Linux, you can reconnect a missing display later. Select an empty display under **Screen edges**, apply the saved layout and review it before turning switching on. Edges that point back to this computer stay inactive. You can clear them without losing your other assignments.

## Getting started

Set **This computer** on the dashboard. Under **Screen edges**, pick another channel beside the display preview. Turn on **Edge switching** from the dashboard or tray. Switching works offline. A channel name belongs to one installation and labels the dashboard, tray and destination menus. A numbered receiver badge identifies a device on a receiver, independently of its Easy-Switch channel.

## Optional Bluetooth sync

Pair the computers in system settings. Set different channels. Press **Find computers** on both within 30 seconds. Wait until each sees the other, then select the matching computers and enable sync on both. Leave clipboard sharing off unless you trust the destination. A Mac can connect to Windows or Linux. Two Macs cannot initiate a link with each other.

Discovery broadcasts a short Bluetooth LE message for up to 30 seconds. Nearby observers can see the channel, connection role, port, a random value and a short digest derived from the Bluetooth address. The digest helps match the OS pairing list and does not authenticate the computer. Choose the intended peer before turning on sync. Neither the computer name nor clipboard contents are sent in the advertisement.

If Bluetooth LE advertising is unavailable, use **Manual setup**. Enter each computer’s Bluetooth address on the other computer and choose one port on both. For a Mac, enable **Other computer is a Mac** on Windows or Linux and start sync there first.

## Windows setup

When 2.x is installed, keep the suggested **Lunifier 3** folder. The two versions have separate settings and launch entries. Enable edges, Bluetooth sync and shortcuts in only one version at a time to avoid conflicts. Existing RC5–RC7 installations retain their previous installation identity.

## Device marks

[Logi Bolt](https://logiwebconnect.com/assets/svg/logo-bolt.svg) and [Unifying](https://logiwebconnect.com/assets/svg/logo-unifying.svg) artwork comes from Logitech. Bluetooth is a mark of Bluetooth SIG. The marks identify device connections and belong to their respective owners.
