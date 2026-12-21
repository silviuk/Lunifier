## Lunifier 2.2.5

[Windows setup](https://github.com/silviuk/Lunifier/releases/download/v2.2.5/Lunifier-Setup-2.2.5.exe) · [Windows portable](https://github.com/silviuk/Lunifier/releases/download/v2.2.5/Lunifier-Windows-2.2.5-x64-portable.zip) · [Ubuntu / Debian](https://github.com/silviuk/Lunifier/releases/download/v2.2.5/lunifier_2.2.5_all.deb)

- Windows setup follows your light or dark theme. It downloads the .NET 10 Desktop Runtime from Microsoft only if needed. The portable ZIP includes the runtime.
- Linux prefers hidraw for Bolt receivers and uses active-session device permissions. Reconnect your receiver after upgrading. Physical testing with the MX Master 4 and Pebble Keys 2 is still pending.
- Identical receivers keep separate device slots. Solaar retries stay on your chosen channel.
- For Bluetooth cursor and clipboard sync, update both computers and keep moving the mouse after crossing an edge. Lunifier waits up to two seconds for motion on the destination. This confirms activity, not the identity of the mouse or keyboard. If you only need switching, choose a nobtsync download.

This release brings the 2.2.4 test changes to the stable channel. Please report any issues with your device model and connection type, without including clipboard contents.
