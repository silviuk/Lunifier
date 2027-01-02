#!/bin/bash
set -euo pipefail
src=src/linux/lunifier-adwaita
extension=lunifier@silviuk.github.io
python3 -m zipfile -c "$extension.zip" src/linux/gnome-extension/{metadata.json,extension.js,gate.js}
for variant in standard nosync; do
    root=$(mktemp -d)
    app=$root/usr/lib/lunifier3
    mkdir -p "$app" "$root/DEBIAN" "$root/usr/share/applications"
    chmod 755 "$root" "$root/DEBIAN"
    tar -C "$src" --exclude=__pycache__ -cf - lunifier | tar -C "$app" -xf -
    install -Dm644 -t "$root/usr/share/gnome-shell/extensions/$extension" src/linux/gnome-extension/{metadata.json,extension.js,gate.js}
    package=lunifier
    other=lunifier-nobtsync
    extras=", bluez"
    if [ "$variant" = nosync ]; then
        cp scripts/no-btsync "$app/lunifier/"
        package=lunifier-nobtsync
        other=lunifier
        extras=""
    fi
    cat > "$root/DEBIAN/control" <<EOF
Package: $package
Conflicts: lunifier3-preview, $other
Replaces: lunifier3-preview, $other
Version: 3.0.0~rc11
Architecture: all
Maintainer: silviuk <silviuk@users.noreply.github.com>
Depends: python3 (>= 3.10), python3-gi, python3-hid, gir1.2-gtk-4.0, gir1.2-adw-1 (>= 1.5)
Recommends: python3-xlib, xclip$extras
Suggests: solaar
Description: Lunifier 3 GNOME release candidate ($variant)
EOF
    install -Dm644 "$src/resources/icon.svg" "$root/usr/share/icons/hicolor/scalable/apps/lunifier.svg"
    install -Dm644 packaging/linux/70-lunifier-hidpp.rules "$root/lib/udev/rules.d/70-lunifier-hidpp.rules"
    install -d "$root/usr/bin"
    cat > "$root/usr/bin/lunifier" <<'EOF'
#!/bin/sh
cd /usr/lib/lunifier3 || exit 1
exec /usr/bin/python3 -Es -m lunifier.desk "$@"
EOF
    chmod 755 "$root/usr/bin/lunifier"
    cat > "$root/usr/share/applications/lunifier.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Lunifier 3.0 RC11
Exec=/usr/bin/lunifier
Icon=lunifier
Categories=Utility;
EOF
    ln -s lunifier "$root/usr/bin/lunifier3"
    cat > "$root/DEBIAN/postinst" <<'EOF'
#!/bin/sh
if [ "$1" = configure ] && command -v udevadm >/dev/null 2>&1; then
    udevadm control --reload-rules || true
    udevadm trigger --subsystem-match=hidraw --action=add || true
fi
exit 0
EOF
    chmod 755 "$root/DEBIAN/postinst"
    file="Lunifier-3-rc11-$variant.deb"
    dpkg-deb --root-owner-group --build "$root" "$file"
    dpkg-deb --info "$file"
    extracted=$(mktemp -d)
    dpkg-deb -x "$file" "$extracted"
    test -x "$extracted/usr/bin/lunifier"
    test -f "$extracted/usr/lib/lunifier3/lunifier/desk.py"
    if [ "$variant" = nosync ]; then
        test -f "$extracted/usr/lib/lunifier3/lunifier/no-btsync"
    else
        test ! -f "$extracted/usr/lib/lunifier3/lunifier/no-btsync"
    fi
done
