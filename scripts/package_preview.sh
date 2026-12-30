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
    extras=", bluez"
    if [ "$variant" = nosync ]; then
        cp scripts/no-btsync "$app/lunifier/"
        extras=""
    fi
    cat > "$root/DEBIAN/control" <<EOF
Package: lunifier3-preview
Version: 3.0.0~preview13
Architecture: all
Maintainer: silviuk <silviuk@users.noreply.github.com>
Depends: python3 (>= 3.10), python3-gi, python3-hid, gir1.2-gtk-4.0, gir1.2-adw-1 (>= 1.5)
Recommends: python3-xlib, xclip$extras
Suggests: solaar
Description: Lunifier 3 GNOME preview ($variant)
EOF
    install -Dm644 "$src/resources/icon.svg" "$root/usr/share/icons/hicolor/scalable/apps/lunifier3.svg"
    install -Dm644 packaging/linux/70-lunifier-hidpp.rules "$root/lib/udev/rules.d/70-lunifier3-hidpp.rules"
    install -d "$root/usr/bin"
    cat > "$root/usr/bin/lunifier3" <<'EOF'
#!/bin/sh
cd /usr/lib/lunifier3 || exit 1
exec /usr/bin/python3 -Es -m lunifier.desk "$@"
EOF
    chmod 755 "$root/usr/bin/lunifier3"
    cat > "$root/usr/share/applications/lunifier3.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Lunifier 3 Preview
Exec=/usr/bin/lunifier3
Icon=lunifier3
Categories=Utility;
EOF
    file="Lunifier-3-preview13-$variant.deb"
    dpkg-deb --root-owner-group --build "$root" "$file"
    dpkg-deb --info "$file"
    extracted=$(mktemp -d)
    dpkg-deb -x "$file" "$extracted"
    test -x "$extracted/usr/bin/lunifier3"
    test -f "$extracted/usr/lib/lunifier3/lunifier/desk.py"
    if [ "$variant" = nosync ]; then
        test -f "$extracted/usr/lib/lunifier3/lunifier/no-btsync"
    else
        test ! -f "$extracted/usr/lib/lunifier3/lunifier/no-btsync"
    fi
done
