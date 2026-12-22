"""Exercise the debug APK on a clean emulator, without any USB device or network send."""
import re
import subprocess
import time
import xml.etree.ElementTree as ET


def adb(*args):
    return subprocess.check_output(["adb", *args], timeout=25)


def node(text):
    for _ in range(3):
        adb("shell", "uiautomator", "dump", "/sdcard/desk.xml")
        root = ET.fromstring(adb("exec-out", "cat", "/sdcard/desk.xml"))
        for item in root.iter("node"):
            if item.get("text") == text:
                return item
        time.sleep(1)
    raise AssertionError(text)


def tap(text):
    x, y, right, bottom = map(int, re.findall(r"\d+", node(text).get("bounds")))
    adb("shell", "input", "tap", str((x+right)//2), str((y+bottom)//2))
    time.sleep(.6)


tap("Bluetooth")
node("Direct Bluetooth needs Android API 37.1 or later and HID access.")
node("Check devices")
tap("Switch to channel 1")
node("Direct Bluetooth needs Android API 37.1 or later and HID access.")
tap("Logitech USB")
tap("Bolt")
tap("Check devices")
node("Connect one matching Bolt or Unifying receiver over USB.")
tap("Switch to channel 2")
tap("Cancel")
tap("Switch to channel 1")
tap("Cancel")
adb("shell", "am", "start", "-S", "-W", "-n", "io.github.silviuk.lunifier/.MainActivity")
time.sleep(3)
node("Check devices")
with open("android-usb.png","wb") as file:
    file.write(adb("exec-out","screencap","-p"))
print("Receiver selection, missing hardware, cancellation and relaunch passed")

adb("shell","am","start","-W","-a","io.github.silviuk.lunifier.channel.3","-n","io.github.silviuk.lunifier/.MainActivity")
time.sleep(2)
node("Switch to channel 3?")
tap("Cancel")
print("Launcher shortcut requires explicit confirmation")
