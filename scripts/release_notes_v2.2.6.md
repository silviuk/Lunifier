## Lunifier 2.2.6

[Windows setup](https://github.com/silviuk/Lunifier/releases/download/v2.2.6/Lunifier-Setup-2.2.6.exe) · [Windows portable](https://github.com/silviuk/Lunifier/releases/download/v2.2.6/Lunifier-Windows-2.2.6-x64-portable.zip) · [Ubuntu / Debian](https://github.com/silviuk/Lunifier/releases/download/v2.2.6/lunifier_2.2.6_all.deb)

- Both Windows installers now ask whether to delete your 2.x settings and logs when you uninstall. **No** keeps them for later. If anything remains, you'll see the paths to check.
- Windows now keeps device buffers available while it waits for pending USB and Bluetooth operations to finish cancelling.
- Linux packages have the same functionality as 2.2.5. Choose a **nobtsync** download if you only use device switching.

### Updating Windows

Choose **Exit** from the tray menu, then run setup over your existing 2.x installation to get the new uninstaller. You can keep your settings during the upgrade.

Portable 2.x copies share the same settings. Some 3.x previews also used the same log files. Removing 2.x data leaves your 3.x settings intact. For unattended uninstall, settings are kept unless you pass `/PURGE`. Use `/LOG="path-to-log"` for the full cleanup report.
