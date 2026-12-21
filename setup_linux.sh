#!/bin/bash
set -e

PROJECT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
echo "=== Lunifier 2.0 Native Linux Setup (GTK4 + Libadwaita) ==="
echo "Project location: $PROJECT_DIR"

# 1. Install udev rule for raw HID++ Logitech device access without root
echo "[1/5] Configuring udev rules for Logitech devices..."
APP_DIR="$PROJECT_DIR/src/linux/lunifier-adwaita"
RULE="$PROJECT_DIR/packaging/linux/70-lunifier-hidpp.rules"
if [ -f "$PROJECT_DIR/run_lunifier.py" ]; then
    APP_DIR="$PROJECT_DIR"
    RULE="$PROJECT_DIR/70-lunifier-hidpp.rules"
fi
legacy=/etc/udev/rules.d/99-logitech-hidpp.rules
if command -v sudo >/dev/null; then
    sudo install -m 644 "$RULE" /etc/udev/rules.d/70-lunifier-hidpp.rules
    if [ -f "$legacy" ]; then
        if [ "$(cat "$legacy")" = 'SUBSYSTEM=="hidraw", ATTRS{idVendor}=="046d", MODE="0666"' ]; then
            sudo rm -- "$legacy"
        else
            echo "Review custom rule $legacy for broad permissions."
        fi
    fi
    sudo udevadm control --reload-rules
    sudo udevadm trigger --subsystem-match=hidraw --action=add
else
    echo "Install $RULE into /etc/udev/rules.d/ as administrator."
fi

# 2. Check recommendations
echo "[2/5] Checking recommended native packages (libadwaita-1, solaar, xdotool, wl-clipboard)..."
for cmd in solaar xdotool wl-paste; do
    if command -v $cmd &> /dev/null; then
        echo "  [OK] $cmd is installed."
    else
        echo "  [INFO] $cmd not found. Optional, but recommended: sudo apt install -y $cmd"
    fi
done

# 3. Check / install Python PyGObject
echo "[3/5] Checking PyGObject and Libadwaita..."
python3 -c "import gi; gi.require_version('Gtk', '4.0'); gi.require_version('Adw', '1'); from gi.repository import Gtk, Adw" 2>/dev/null || {
    echo "  Installing GTK4 & Libadwaita packages..."
    if command -v sudo &> /dev/null; then
        sudo apt update && sudo apt install -y python3-gi python3-gi-cairo gir1.2-gtk-4.0 gir1.2-adw-1 libadwaita-1-0 || true
    fi
}

# Ensure the system Python HIDAPI binding is available.
if ! /usr/bin/python3 -c 'import importlib.util; assert importlib.util.find_spec("hidraw") or importlib.util.find_spec("hid")' 2>/dev/null; then
    if command -v sudo >/dev/null 2>&1; then
        sudo apt update && sudo apt install -y python3-hid
    else
        echo "Install python3-hid using your package manager."
    fi
fi

# 4. Install Desktop Entry, Panel and System Icons for current user
echo "[4/5] Installing Scalable Vector Icons & Desktop Entry..."
APPS_DIR="$HOME/.local/share/applications"
mkdir -p "$APPS_DIR"

for sz in 16 24 32 48 64 128 256 512; do
    mkdir -p "$HOME/.local/share/icons/hicolor/${sz}x${sz}/apps"
    mkdir -p "$HOME/.local/share/icons/hicolor/${sz}x${sz}/status"
    if [ -f "$APP_DIR/resources/icons/${sz}x${sz}.png" ]; then
        cp "$APP_DIR/resources/icons/${sz}x${sz}.png" "$HOME/.local/share/icons/hicolor/${sz}x${sz}/apps/lunifier.png"
        cp "$APP_DIR/resources/icons/${sz}x${sz}.png" "$HOME/.local/share/icons/hicolor/${sz}x${sz}/apps/lunifier-panel.png"
        cp "$APP_DIR/resources/icons/${sz}x${sz}.png" "$HOME/.local/share/icons/hicolor/${sz}x${sz}/status/lunifier.png"
        cp "$APP_DIR/resources/icons/${sz}x${sz}.png" "$HOME/.local/share/icons/hicolor/${sz}x${sz}/status/lunifier-panel.png"
    fi
done

mkdir -p "$HOME/.local/share/icons/hicolor/scalable/apps"
mkdir -p "$HOME/.local/share/icons/hicolor/scalable/status"
if [ -f "$APP_DIR/resources/icon.svg" ]; then
    cp "$APP_DIR/resources/icon.svg" "$HOME/.local/share/icons/hicolor/scalable/apps/lunifier.svg"
    cp "$APP_DIR/resources/icon.svg" "$HOME/.local/share/icons/hicolor/scalable/apps/lunifier-panel.svg"
    cp "$APP_DIR/resources/icon.svg" "$HOME/.local/share/icons/hicolor/scalable/status/lunifier.svg"
    cp "$APP_DIR/resources/icon.svg" "$HOME/.local/share/icons/hicolor/scalable/status/lunifier-panel.svg"
fi

rm -f "$APPS_DIR/lunifier-nobtsync.desktop"

cat << EOF > "$APPS_DIR/lunifier.desktop"
[Desktop Entry]
Name=Lunifier
Comment=Seamless Logitech Easy-Switch Flow across Systems
Exec=python3 $APP_DIR/run_lunifier.py --gui
Icon=lunifier
Terminal=false
Type=Application
Categories=Utility;HardwareSettings;
Keywords=Logitech;Easy-Switch;Flow;Unifying;Bolt;Bluetooth;Mouse;Keyboard;
StartupNotify=true
StartupWMClass=lunifier
Path=$APP_DIR
EOF

# Install AppStream metainfo
METAINFO_DIR="$HOME/.local/share/metainfo"
mkdir -p "$METAINFO_DIR"
if [ -f "$PROJECT_DIR/packaging/linux/lunifier.metainfo.xml" ]; then
    cp "$PROJECT_DIR/packaging/linux/lunifier.metainfo.xml" "$METAINFO_DIR/io.github.silviuk.lunifier.metainfo.xml"
    cp "$PROJECT_DIR/packaging/linux/lunifier.metainfo.xml" "$METAINFO_DIR/lunifier.metainfo.xml"
fi

# Update desktop and icon databases if available
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$APPS_DIR" || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -f -t "$HOME/.local/share/icons/hicolor" >/dev/null 2>&1 || true

# 5. Create systemd user service
echo "[5/5] Setting up systemd user service (optional autostart)..."
SERVICE_DIR="$HOME/.config/systemd/user"
mkdir -p "$SERVICE_DIR"
cat << EOF > "$SERVICE_DIR/lunifier.service"
[Unit]
Description=Lunifier 2.0 Native Daemon - Logitech Easy-Switch Flow
After=graphical-session.target

[Service]
Type=simple
ExecStart=/usr/bin/python3 $APP_DIR/run_lunifier.py --daemon
WorkingDirectory=$APP_DIR
Restart=always
RestartSec=3

[Install]
WantedBy=graphical-session.target
EOF

echo ""
echo "=== Setup Completed Successfully! ==="
echo "Application icon and desktop entry installed in your app menu."
echo "To launch settings GUI:  python3 src/linux/lunifier-adwaita/run_lunifier.py --gui"
echo "To run background daemon: python3 src/linux/lunifier-adwaita/run_lunifier.py --daemon"
echo "To enable autostart:     systemctl --user enable --now lunifier.service"
