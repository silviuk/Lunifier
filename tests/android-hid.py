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


def screenshot(suffix):
    with open("paired"+suffix+".png","wb") as file:
        file.write(adb("exec-out","screencap","-p"))


screenshot("-start")
node("Bluetooth")
tap("Check devices")
time.sleep(3)
screenshot("-result")
adb("shell","uiautomator","dump","/sdcard/desk.xml")
root=ET.fromstring(adb("exec-out","cat","/sdcard/desk.xml"))
labels=[i.get("text") for i in root.iter("node") if i.get("text")]
print("Android HID result",labels)
assert any("HID" in label or "No compatible Bluetooth" in label for label in labels)
adb("shell","pidof","io.github.silviuk.lunifier")
