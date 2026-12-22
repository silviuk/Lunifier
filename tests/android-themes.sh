#!/usr/bin/env bash
set -eu
adb install src/android/build/outputs/apk/debug/*.apk
app=io.github.silviuk.lunifier
if adb shell dumpsys package "$app" | grep -q 'android.permission.INTERNET'; then
    echo "Unexpected network permission"
    exit 1
fi
for mode in yes no; do
    adb shell cmd uimode night "$mode"
    adb shell am start -S -W -n "$app/.MainActivity"
    sleep 4
    adb shell pidof "$app"
    adb shell uiautomator dump /sdcard/desk.xml
    adb shell cat /sdcard/desk.xml | grep -q 'Switch to channel 1'
    adb exec-out screencap -p > "android-$mode.png"
done
adb shell cat /sdcard/desk.xml | grep -q 'Logitech USB'

python3 tests/android-controls.py
